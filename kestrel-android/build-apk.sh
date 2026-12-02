#!/usr/bin/env bash
set -euo pipefail

echo "[1/3] Compiling Rust core for arm64-v8a & armeabi-v7a (LTO + strip)..."
cd rust-core
cargo ndk -t arm64-v8a -t armeabi-v7a -o ../android/app/src/main/jniLibs build --release
cd ..

echo "[2/3] Building release APK with Gradle..."
cd android
./gradlew assembleRelease

echo "[3/3] Done! APK generated at android/app/build/outputs/apk/release/"
