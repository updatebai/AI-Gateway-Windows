package dev.aigw.core.gateway

import dev.aigw.core.InMemoryKeyValueStore
import dev.aigw.core.provider.AuthKind
import dev.aigw.core.provider.ChatCall
import dev.aigw.core.provider.DeviceAuthPoll
import dev.aigw.core.provider.DeviceAuthTicket
import dev.aigw.core.provider.DeviceCodeSupport
import dev.aigw.core.provider.ErrorKind
import dev.aigw.core.provider.FailedChatCall
import dev.aigw.core.provider.Provider
import dev.aigw.core.provider.ProviderAccount
import dev.aigw.core.provider.ProviderModel
import dev.aigw.core.provider.ProviderModelCatalogView
import dev.aigw.core.provider.UpstreamError
import kotlin.test.Test
import kotlin.test.assertTrue

/**
 * 账号池变化（登录 / 删除 / 停用）后，模型目录快照必须立即失效：
 * 否则「登录成功，但 60 秒内模型目录里看不到新供应商的模型」，用户会以为拉取失败。
 */
class ModelSnapshotInvalidationTest {

    /** 只在「有账号」时才报模型的假设备码供应商（和 Qoder 的表现一致）。 */
    private class AccountGatedProvider : Provider, DeviceCodeSupport {
        override val id = "fakeacc"
        override val displayName = "Fake Account"
        override val authKind = AuthKind.DEVICE_CODE

        override fun listModels(account: ProviderAccount?): ProviderModelCatalogView =
            if (account == null) {
                ProviderModelCatalogView(emptyList(), false, "")
            } else {
                ProviderModelCatalogView(listOf(ProviderModel("fm-1", "Fake Model")), false, "")
            }

        override fun resolveModel(requested: String): String = requested
        override fun openChat(account: ProviderAccount, openAiBody: String): ChatCall = FailedChatCall(500, "nope")
        override fun classify(status: Int, body: String): UpstreamError = UpstreamError(ErrorKind.SERVER, body)
        override fun startDeviceAuth(region: String): DeviceAuthTicket = DeviceAuthTicket("https://example.test/login", "st")
        override fun pollDeviceAuth(state: String, region: String): DeviceAuthPoll =
            DeviceAuthPoll.Success(ProviderAccount(id, "u1", "测试账号", "{}"))
    }

    private fun engineWithFake(): GatewayEngine {
        val engine = GatewayEngine(InMemoryKeyValueStore())
        engine.registry.register(AccountGatedProvider())
        return engine
    }

    @Test
    fun `登录新账号后模型目录快照立即失效`() {
        val engine = engineWithFake()
        // 第一次聚合：没有账号 → 快照里没有该供应商的模型
        assertTrue(engine.models().none { it.fullId == "fakeacc/fm-1" }, "登录前不应有模型")
        // 登录（设备码轮询成功 → adopt）
        val poll = engine.pollDeviceAuth("fakeacc", "st")
        assertTrue(poll is DeviceAuthPoll.Success, "假登录应成功：$poll")
        // 不等待快照 60 秒 TTL，第二次聚合就应该看到模型
        assertTrue(engine.models().any { it.fullId == "fakeacc/fm-1" }, "登录成功后快照必须已失效，模型目录立刻可见")
    }

    @Test
    fun `删除账号后模型目录快照立即失效`() {
        val engine = engineWithFake()
        engine.pollDeviceAuth("fakeacc", "st")
        assertTrue(engine.models().any { it.fullId == "fakeacc/fm-1" })
        assertTrue(engine.removeAccount("fakeacc", "u1"))
        assertTrue(engine.models().none { it.fullId == "fakeacc/fm-1" }, "删号后快照必须失效，模型随之消失")
    }

    @Test
    fun `停用账号后模型目录快照立即失效`() {
        val engine = engineWithFake()
        engine.pollDeviceAuth("fakeacc", "st")
        assertTrue(engine.models().any { it.fullId == "fakeacc/fm-1" })
        engine.setAccountEnabled("fakeacc", "u1", enabled = false)
        assertTrue(engine.models().none { it.fullId == "fakeacc/fm-1" }, "停用后该账号不再参与选号，模型目录不应再列出")
    }
}
