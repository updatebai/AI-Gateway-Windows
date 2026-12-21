package dev.aigw.core.usage

import dev.aigw.core.InMemoryKeyValueStore
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertTrue

/** 额度变动账本：最新在前、容量裁剪、持久化重载与清空。 */
class QuotaChangeLogTest {

    private fun change(at: Long, before: Long, after: Long, cause: String = "手动刷新") =
        QuotaChange(at, "loomy", "u1", "账号", before, after, "credits", cause)

    @Test
    fun `add keeps newest first and trims capacity`() {
        val log = QuotaChangeLog(InMemoryKeyValueStore(), capacity = 2)
        log.add(change(1, 100, 90))
        log.add(change(2, 90, 80))
        log.add(change(3, 80, 120, "签到后刷新"))

        val items = log.list()
        assertEquals(2, items.size)
        assertEquals(3L, items[0].atMillis, "最新在前")
        assertEquals(40L, items[0].delta)
        assertEquals(2L, items[1].atMillis, "超容量丢最旧的")
        assertEquals(-10L, items[1].delta)
    }

    @Test
    fun `persists reloads and clears`() {
        val store = InMemoryKeyValueStore()
        val first = QuotaChangeLog(store)
        first.add(change(10, 50, 30, "对话后刷新"))
        first.add(change(20, 30, 130, "签到后刷新"))

        val second = QuotaChangeLog(store)
        val items = second.list()
        assertEquals(listOf(20L, 10L), items.map { it.atMillis })
        assertEquals("签到后刷新", items[0].cause)
        assertEquals(100L, items[0].delta)
        assertEquals("对话后刷新", items[1].cause)
        assertEquals("u1", items[1].uid)
        assertEquals("账号", items[1].nickname)
        assertTrue(items[1].unit == "credits")

        second.clear()
        assertEquals(0, second.list().size)
        assertEquals(0, QuotaChangeLog(store).list().size, "清空也要落盘")
    }
}
