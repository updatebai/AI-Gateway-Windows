package dev.aigw.server

import com.google.gson.JsonObject
import java.io.File

/**
 * 更新检查器（二创版）。
 *
 * 原实现会去拉作者 GitHub 仓库里的 update.json，并在判定「强制更新」时落一个闸门文件
 * 把本机网关停掉（`.update-gate.json`）——那等于把服务的启停权交给了外部仓库。
 * 二创版移除了在线更新检查与强制闸门：
 * - 不发任何网络请求；
 * - 不读、不写闸门文件（旧版本遗留的 `.update-gate.json` 不再生效）；
 * - 对外 JSON 形状保持不变，前端「检查更新」只会得到明确的「已移除」提示。
 */
internal class UpdateChecker(@Suppress("unused") private val dataDir: File? = null) {

    /** 强制更新闸门已移除：永远是 false。 */
    val gateClosed: Boolean = false

    /** 闸门原因：永远为空。 */
    val gateReason: String = ""

    /** 「检查更新」：不联网，纯自用构建直接返回已关闭说明。 */
    fun check(@Suppress("unused") refresh: Boolean): JsonObject = baseJson().apply {
        addProperty("ok", false)
        addProperty("checked", true)
        addProperty("message", "纯自用构建，已关闭更新检查")
        addProperty("checkedAt", System.currentTimeMillis())
        addProperty("cached", false)
    }

    /** 心跳快照里的只读视图：不联网。 */
    fun peek(): JsonObject = baseJson().apply {
        addProperty("ok", true)
        addProperty("checked", false)
    }

    private fun baseJson(): JsonObject = JsonObject().apply {
        addProperty("current", APP_VERSION)
        addProperty("latest", APP_VERSION)
        addProperty("hasUpdate", false)
        addProperty("mandatory", false)
        addProperty("force", false)
        addProperty("minVersion", "")
        addProperty("downloadUrl", "")
        addProperty("downloadName", "")
        addProperty("releaseNotes", "")
        addProperty("gateClosed", false)
        addProperty("gateReason", "")
    }

    companion object {
        /**
         * 版本比较：`0.9.10` 必须大于 `0.9.9`（纯字符串比会判反）。
         * 按 `.` 切段，两边同段都取数值就按数值比，任一段不是数字则退回字典序。
         */
        fun compareVersion(a: String, b: String): Int {
            val pa = splitVersion(a)
            val pb = splitVersion(b)
            val n = maxOf(pa.size, pb.size)
            for (i in 0 until n) {
                val x = pa.getOrElse(i) { "0" }
                val y = pb.getOrElse(i) { "0" }
                val xn = x.toIntOrNull()
                val yn = y.toIntOrNull()
                val cmp = if (xn != null && yn != null) xn.compareTo(yn) else x.compareTo(y)
                if (cmp != 0) return cmp
            }
            return 0
        }

        private fun splitVersion(v: String): List<String> =
            v.trim()
                .substringBefore('-')
                .substringBefore('+')
                .split('.')
                .filter { it.isNotBlank() }
    }
}
