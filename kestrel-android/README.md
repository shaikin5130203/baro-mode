# Kestrel — Rust Proxy Client for Android

Минималистичная альтернатива Happ для Android, построенная вокруг ядра на **Rust 2024** (`tokio`, `rustls`, `zeroize`) и нативного интерфейса **Jetpack Compose**.

## Активные параметры безопасности в сборке
- Strict TLS (rustls + WebPKI): **Включено**
- Блокировка allowInsecure-узлов: **Включено**
- Android Keystore (AES-256-GCM): **Включено**
- DNS-over-HTTPS изоляция: **Включено**
- Kill-Switch маршрутизация: **Включено**
- Запрет unsafe в ядре Rust: **#![deny(unsafe_code)]**

## Сборка APK локально
1. Установите Rust, Android NDK r26+ и `cargo install cargo-ndk`.
2. Добавьте target-архитектуры:
   `rustup target add aarch64-linux-android armv7-linux-androideabi`
3. Запустите:
   `./build-apk.sh`

## Автосборка APK через GitHub Actions
Загрузите архив в репозиторий GitHub — workflow `.github/workflows/build-apk.yml` автоматически соберёт готовый `.apk` артефакт.
