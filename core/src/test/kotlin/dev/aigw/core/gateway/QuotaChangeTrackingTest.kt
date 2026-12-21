package dev.aigw.core.gateway

import dev.aigw.core.InMemoryKeyValueStore
import dev.aigw.core.provider.AuthKind
import dev.aigw.core.provider.ChatCall
import dev.aigw.core.provider.CreditInfo
import dev.aigw.core.provider.ErrorKind
import dev.aigw.core.provider.Provider
import dev.aigw.core.provider.ProviderAccount
import dev.aigw.core.provider.ProviderModelCatalogView
import dev.aigw.core.provider.UpstreamError
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertTrue

/**
 * 额度变动账本挂钩：刷新额度成功且余额确实变化才记一条，首次获取/数字没动/刷新失败都不记。
 */
class QuotaChangeTrackingTest {

    private class BalanceProvider(var balance: Long, var known: Boolean = true) : Provider {
        override val id = "balance"
        override val displayName = "余额供应商"
        override val authKind = AuthKind.NONE

        override fun listModels(account: ProviderAccount?) = ProviderModelCatalogView(emptyList(), true, "")
        override fun resolveModel(requested: String) = requested
        override fun classify(status: Int, body: String) = UpstreamError(ErrorKind.SERVER, body)
        override fun openChat(account: ProviderAccount, openAiBody: String): ChatCall = throw UnsupportedOperationException()

        override fun creditInfo(account: ProviderAccount): CreditInfo =
            if (known) CreditInfo(balance, true, "测试余额", "credits") else CreditInfo(0, false, "上游不可用")
    }

    @Test
    fun `刷新额度只在已知余额变化时记账`() {
        var now = 1_000_000L
        val engine = GatewayEngine(InMemoryKeyValueStore(), nowMillis = { now })
        val provider = BalanceProvider(100)
        engine.registry.register(provider)
        engine.pool.upsert(ProviderAccount(provider.id, "u1", "账号一", "{}"))

        engine.refreshCredits(provider.id, "u1")
        assertTrue(engine.quotaChanges().isEmpty(), "首次拿到余额是「知道有多少」，不是「入账」")

        provider.balance = 70
        now += 5_000L
        engine.refreshCredits(provider.id, "u1", "对话后刷新")
        val spent = engine.quotaChanges().single()
        assertEquals(100L, spent.before)
        assertEquals(70L, spent.after)
        assertEquals(-30L, spent.delta)
        assertEquals("对话后刷新", spent.cause)
        assertEquals("credits", spent.unit)
        assertEquals("账号一", spent.nickname)
        assertEquals(now, spent.atMillis)

        engine.refreshCredits(provider.id, "u1")
        assertEquals(1, engine.quotaChanges().size, "余额没动不记")

        provider.balance = 170
        engine.refreshAllCredits(cause = "签到后刷新")
        assertEquals(2, engine.quotaChanges().size)
        assertEquals(100L, engine.quotaChanges().first().delta)
        assertEquals("签到后刷新", engine.quotaChanges().first().cause)

        provider.known = false
        provider.balance = 0
        engine.refreshCredits(provider.id, "u1")
        assertEquals(2, engine.quotaChanges().size, "刷新失败不记")

        // 之后重新拿到余额：旧值已标未知，不把这次当成一次变动
        provider.known = true
        provider.balance = 150
        engine.refreshCredits(provider.id, "u1")
        assertEquals(2, engine.quotaChanges().size)
    }
}
