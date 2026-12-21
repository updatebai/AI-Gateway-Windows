package dev.aigw.core.gateway

import dev.aigw.core.InMemoryKeyValueStore
import java.io.ByteArrayOutputStream
import java.net.Socket
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertTrue

/** 直接对真实 HTTP 端口发请求，覆盖路由、鉴权与请求体解析。 */
class GatewayHttpServerTest {

    private fun withServer(
        configure: (GatewayEngine) -> Unit = {},
        block: (port: Int) -> Unit,
    ) {
        val engine = GatewayEngine(InMemoryKeyValueStore())
        configure(engine)
        val server = GatewayHttpServer(engine, "127.0.0.1", 0)
        server.start(0, true)
        try {
            block(server.listeningPort)
        } finally {
            server.stop()
        }
    }

    private fun send(port: Int, request: String): String = Socket("127.0.0.1", port).use { socket ->
        socket.soTimeout = 15_000
        socket.getOutputStream().write(request.toByteArray(Charsets.UTF_8))
        socket.getOutputStream().flush()
        socket.getInputStream().readBytes().toString(Charsets.UTF_8)
    }

    private fun post(port: Int, body: String, extraHeaders: String = ""): String = send(
        port,
        "POST /v1/chat/completions HTTP/1.1\r\n" +
            "Host: 127.0.0.1\r\n" +
            "Content-Type: application/json\r\n" +
            "Content-Length: ${body.toByteArray(Charsets.UTF_8).size}\r\n" +
            extraHeaders +
            "Connection: close\r\n\r\n" + body,
    )

    @Test
    fun `没有可用账号时返回 OpenAI 结构的 503`() {
        withServer { port ->
            val response = post(port, """{"model":"glm-5.2","messages":[{"role":"user","content":"hi"}]}""")
            assertTrue(response.startsWith("HTTP/1.1 503"), response.lineSequence().first())
            assertTrue(response.contains("no_healthy_account"))
        }
    }

    @Test
    fun `分块请求体被正确解析而不是挂住`() {
        withServer { port ->
            val body = """{"model":"glm-5.2","messages":[{"role":"user","content":"hi"}]}"""
            // 故意拆成两个分块，模拟流式发送请求体的客户端
            val first = body.substring(0, 20)
            val second = body.substring(20)
            val chunked = "POST /v1/chat/completions HTTP/1.1\r\n" +
                "Host: 127.0.0.1\r\n" +
                "Content-Type: application/json\r\n" +
                "Transfer-Encoding: chunked\r\n" +
                "Connection: close\r\n\r\n" +
                Integer.toHexString(first.toByteArray(Charsets.UTF_8).size) + "\r\n" + first + "\r\n" +
                Integer.toHexString(second.toByteArray(Charsets.UTF_8).size) + "\r\n" + second + "\r\n" +
                "0\r\n\r\n"
            val response = send(port, chunked)
            // 请求体若没被正确读出会退化成「请求体不是合法 JSON」或直接超时
            assertTrue(response.startsWith("HTTP/1.1 503"), response.lineSequence().first())
            assertTrue(response.contains("no_healthy_account"))
        }
    }

    @Test
    fun `不带账号时模型列表为空但接口正常`() {
        // 模型目录只在登录后拉取：没有账号时返回空列表，但 /v1/models 仍是合法的
        // OpenAI 结构（客户端不该因此报错）。
        withServer { port ->
            val response = send(
                port,
                "GET /v1/models HTTP/1.1\r\nHost: 127.0.0.1\r\nConnection: close\r\n\r\n",
            )
            assertTrue(response.startsWith("HTTP/1.1 200"), response.lineSequence().first())
            assertTrue(response.contains("\"object\":\"list\""), "应返回标准 list 结构")
            // 登录后才拉取的供应商（Trae / WorkBuddy）没有账号时不该冒充内置快照。
            assertTrue(
                !response.contains("\"trae-cn/") && !response.contains("\"trae-global/"),
                "Trae 无账号时不该列出模型",
            )
            assertTrue(
                !response.contains("\"codebuddy-cn/") && !response.contains("\"codebuddy-global/"),
                "WorkBuddy 无账号时不该列出模型",
            )
        }
    }

    @Test
    fun `关闭无 Key 调用后缺 Key 会被拒`() {
        withServer(configure = { engine ->
            engine.updateSettings(engine.settings().copy(apiKey = "secret", allowNoKey = false))
        }) { port ->
            val withoutKey = send(
                port,
                "GET /v1/models HTTP/1.1\r\nHost: 127.0.0.1\r\nConnection: close\r\n\r\n",
            )
            assertTrue(withoutKey.startsWith("HTTP/1.1 401"), withoutKey.lineSequence().first())

            val withKey = send(
                port,
                "GET /v1/models HTTP/1.1\r\nHost: 127.0.0.1\r\nAuthorization: Bearer secret\r\nConnection: close\r\n\r\n",
            )
            assertTrue(withKey.startsWith("HTTP/1.1 200"), withKey.lineSequence().first())
        }
    }

    @Test
    fun `请求体不是 JSON 时返回 400`() {
        withServer { port ->
            val response = post(port, "not-json")
            assertTrue(response.startsWith("HTTP/1.1 400"), response.lineSequence().first())
            assertTrue(response.contains("invalid_request"))
        }
    }

    @Test
    fun `超过 8MB 的请求体不再被网关以 413 拒绝`() {
        withServer { port ->
            // 9 MB 请求体：旧实现在读体阶段截断并返回 413 payload_too_large；
            // 二创版移除了网关自身的请求体上限，请求应完整读入并进入路由（无账号 → 503）。
            val padding = "x".repeat(9 * 1024 * 1024)
            val body = """{"model":"glm-5.2","messages":[{"role":"user","content":"$padding"}]}"""
            val response = post(port, body)
            assertTrue(response.startsWith("HTTP/1.1 503"), response.lineSequence().first())
            assertTrue(!response.contains("payload_too_large"), "不应再出现 payload_too_large")
            assertTrue(response.contains("no_healthy_account"), "应进入路由后因无账号返回 503")
        }
    }

    @Test
    fun `登录回调缺参数时返回可读的错误页`() {
        withServer { port ->
            val response = send(
                port,
                "GET /authorize?foo=1 HTTP/1.1\r\nHost: 127.0.0.1\r\nConnection: close\r\n\r\n",
            )
            assertTrue(response.startsWith("HTTP/1.1 200"), response.lineSequence().first())
            assertTrue(response.contains("text/html"))
            assertTrue(response.contains("登录失败"))
        }
    }

    @Test
    fun `普通响应带 CORS 头`() {
        withServer { port ->
            val response = send(
                port,
                "GET /v1/models HTTP/1.1\r\nHost: 127.0.0.1\r\nConnection: close\r\n\r\n",
            )
            assertTrue(response.contains("Access-Control-Allow-Origin: *"), response)
        }
    }

    @Test
    fun `CORS 白名单只对命中来源回显`() {
        withServer(
            configure = {
                it.updateSettings(it.settings().copy(corsAllowedOrigins = "https://ok.example.com"))
            },
        ) { port ->
            val hit = send(
                port,
                "GET /v1/models HTTP/1.1\r\nHost: 127.0.0.1\r\nOrigin: https://ok.example.com\r\nConnection: close\r\n\r\n",
            )
            assertTrue(hit.contains("Access-Control-Allow-Origin: https://ok.example.com"), hit)
            assertTrue(hit.contains("Vary: Origin"), hit)

            // 未命中的来源不发 CORS 头：浏览器侧会被同源策略拦下
            val miss = send(
                port,
                "GET /v1/models HTTP/1.1\r\nHost: 127.0.0.1\r\nOrigin: https://evil.example.com\r\nConnection: close\r\n\r\n",
            )
            assertTrue(!miss.contains("Access-Control-Allow-Origin"), miss)
        }
    }

    @Test
    fun `局域网暴露时无 Key 调用不再对非本机放行`() {
        // 回归：exposeLan + allowNoKey 曾让同网段任何设备直接白嫖额度。
        // 直接测判定函数：真实 remoteIp 在回环测试里伪造不了。
        val engine = GatewayEngine(InMemoryKeyValueStore())
        val server = GatewayHttpServer(engine, "127.0.0.1", 0)

        // 本机：无论是否监听局域网都免 Key
        assertTrue(server.noKeyAllowedFor("127.0.0.1", exposeLan = true, allowNoKey = true))
        assertTrue(server.noKeyAllowedFor("::1", exposeLan = true, allowNoKey = true))
        // 未开局域网：不会收到非本机请求，行为不变
        assertTrue(server.noKeyAllowedFor("192.168.1.50", exposeLan = false, allowNoKey = true))
        // 开了局域网 + 无 Key：同网段设备必须带 Key
        assertTrue(!server.noKeyAllowedFor("192.168.1.50", exposeLan = true, allowNoKey = true))
        // 关了「无 Key 调用」：谁都要带 Key
        assertTrue(!server.noKeyAllowedFor("127.0.0.1", exposeLan = false, allowNoKey = false))
    }

    @Test
    fun `Origin 判定只放行无 Origin 与回环源`() {
        val engine = GatewayEngine(InMemoryKeyValueStore())
        val server = GatewayHttpServer(engine, "127.0.0.1", 0)
        assertFalse(server.isForeignBrowserOrigin(null), "无 Origin（curl / SDK）不算外站")
        assertFalse(server.isForeignBrowserOrigin(""), "空 Origin 不算外站")
        assertFalse(server.isForeignBrowserOrigin("http://127.0.0.1:8792"), "回环网页源放行")
        assertFalse(server.isForeignBrowserOrigin("http://localhost:3000"), "localhost 源放行")
        assertFalse(server.isForeignBrowserOrigin("http://[::1]:5173"), "IPv6 回环源放行")
        assertTrue(server.isForeignBrowserOrigin("https://evil.example"), "公网网页源按外站处理")
        assertTrue(server.isForeignBrowserOrigin("null"), "file:// / 沙箱 iframe 的 null Origin 按外站处理")
        assertTrue(server.isForeignBrowserOrigin("http://127.0.0.1.evil.example"), "前缀伪造的域名按外站处理")
    }

    @Test
    fun `外站网页不能用免 Key 调用本机网关`() {
        withServer { port ->
            val body = """{"model":"glm-5.2","messages":[{"role":"user","content":"hi"}]}"""
            // 外站网页（Origin 非回环）：免 Key 被拒
            val evil = post(port, body, "Origin: https://evil.example\r\n")
            assertTrue(evil.startsWith("HTTP/1.1 401"), evil.lineSequence().first())
            assertTrue(evil.contains("invalid_api_key"))
            assertTrue(evil.contains("浏览器跨站请求"), evil)
            // Origin: null（file:// 页面等）同样按外站处理
            val nullOrigin = post(port, body, "Origin: null\r\n")
            assertTrue(nullOrigin.startsWith("HTTP/1.1 401"), nullOrigin.lineSequence().first())
            // 无 Origin 的本机脚本 / SDK：照旧免 Key（进入路由 → 无账号 503）
            val script = post(port, body)
            assertTrue(script.startsWith("HTTP/1.1 503"), script.lineSequence().first())
            // 回环源网页（本机管理台 / 本地 Web UI）：仍可免 Key
            val localPage = post(port, body, "Origin: http://127.0.0.1:8792\r\n")
            assertTrue(localPage.startsWith("HTTP/1.1 503"), localPage.lineSequence().first())
        }
    }

    @Test
    fun `带正确 Key 的外站网页请求不受 Origin 限制`() {
        withServer(configure = { engine ->
            engine.updateSettings(engine.settings().copy(apiKey = "secret", allowNoKey = false))
        }) { port ->
            val body = """{"model":"glm-5.2","messages":[{"role":"user","content":"hi"}]}"""
            val noKey = post(port, body, "Origin: https://app.example.com\r\n")
            assertTrue(noKey.startsWith("HTTP/1.1 401"), noKey.lineSequence().first())
            val withKey = post(port, body, "Origin: https://app.example.com\r\nAuthorization: Bearer secret\r\n")
            assertTrue(withKey.startsWith("HTTP/1.1 503"), withKey.lineSequence().first())
        }
    }

    @Test
    fun `OPTIONS 预检直接放行`() {
        withServer { port ->
            val response = send(
                port,
                "OPTIONS /v1/chat/completions HTTP/1.1\r\n" +
                    "Host: 127.0.0.1\r\n" +
                    "Origin: http://localhost\r\n" +
                    "Access-Control-Request-Method: POST\r\n" +
                    "Connection: close\r\n\r\n",
            )
            assertTrue(response.startsWith("HTTP/1.1 204"), response.lineSequence().first())
            assertTrue(response.contains("Access-Control-Allow-Origin: *"))
            assertTrue(response.contains("POST"))
        }
    }

    @Test
    fun `credits 端点返回 providers 列表结构`() {
        withServer { port ->
            val response = send(
                port,
                "GET /v1/credits HTTP/1.1\r\n" +
                    "Host: 127.0.0.1\r\n" +
                    "Connection: close\r\n\r\n",
            )
            assertTrue(response.startsWith("HTTP/1.1 200 OK"), response.lineSequence().first())
            assertTrue(response.contains("\"providers\":"))
        }
    }
}

class ChunkWriterTest {

    @Test
    fun `按 HTTP 分块编码写出并收尾`() {
        val out = ByteArrayOutputStream()
        val writer = ChunkWriter(out)
        writer.write("你好")
        writer.write("")
        writer.finish()

        val expected = Integer.toHexString("你好".toByteArray(Charsets.UTF_8).size) + "\r\n你好\r\n0\r\n\r\n"
        assertEquals(expected, out.toString("UTF-8"))
    }

    @Test
    fun `收尾后的写入会被丢弃，不会把分块帧写坏`() {
        val out = ByteArrayOutputStream()
        val writer = ChunkWriter(out)
        writer.finish()
        writer.write("迟到的数据")
        writer.finish()

        assertEquals("0\r\n\r\n", out.toString("UTF-8"))
    }
}

class SseResponseTest {

    @Test
    fun `流式响应自带 CORS 头并以分块结束`() {
        val out = ByteArrayOutputStream()
        val scheduler = java.util.concurrent.Executors.newSingleThreadScheduledExecutor()
        try {
            SseResponse(scheduler) { writer -> writer.write("data: [DONE]\n\n") }.send(out)
        } finally {
            scheduler.shutdownNow()
        }

        val text = out.toString("UTF-8")
        assertTrue(text.contains("Content-Type: text/event-stream"), text)
        assertTrue(text.contains("Transfer-Encoding: chunked"), text)
        assertTrue(text.contains("Access-Control-Allow-Origin: *"), text)
        assertTrue(text.endsWith("0\r\n\r\n"), text)
        assertTrue(text.contains("data: [DONE]"), text)
    }
}
