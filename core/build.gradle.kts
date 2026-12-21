import org.jetbrains.kotlin.gradle.dsl.JvmTarget

plugins {
    id("org.jetbrains.kotlin.jvm")
}

java {
    sourceCompatibility = JavaVersion.VERSION_17
    targetCompatibility = JavaVersion.VERSION_17
}

kotlin {
    compilerOptions {
        jvmTarget.set(JvmTarget.JVM_17)
    }
}

dependencies {
    // 仅使用 Android 上同样可用的 API（HttpURLConnection + 纯 Java 库），使 :core 既能
    // 在本机 JVM 直接跑测试/联调，也能原样打进 Android 应用。
    implementation("com.google.code.gson:gson:2.11.0")
    implementation("org.nanohttpd:nanohttpd:2.3.1")
    // Qoder 客户端内嵌 WASM（加密推理请求）的纯 Java 运行时：Chicory 解释器（传递依赖 wasm）。
    // 只用 runtime，不用 compiler：1.7.5 的编译模式对 __wbg_requestresult_free 会抛
    // ArrayIndexOutOfBoundsException（解释模式正常），且解释模式实测足够快。
    implementation("com.dylibso.chicory:runtime:1.7.5")
    testImplementation(kotlin("test"))
}

tasks.test {
    useJUnitPlatform()
}
