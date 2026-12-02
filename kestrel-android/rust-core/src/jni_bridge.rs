use crate::CORE_SECURITY_DEFAULTS;
use crate::subscription::parse_subscription;
use crate::tunnel::TunnelEngine;
use jni::JNIEnv;
use jni::objects::{JClass, JString};
use jni::sys::{jboolean, jint, JNI_TRUE};
use std::sync::OnceLock;

static ENGINE: OnceLock<TunnelEngine> = OnceLock::new();

#[unsafe(no_mangle)]
pub extern "system" fn Java_dev_kestrel_vpn_RustCore_startTunnel(
    mut env: JNIEnv,
    _class: JClass,
    tun_fd: jint,
    uri: JString,
) -> jboolean {
    let uri_str: String = match env.get_string(&uri) {
        Ok(s) => s.into(),
        Err(_) => return 0,
    };

    let nodes = match parse_subscription(&uri_str, &CORE_SECURITY_DEFAULTS) {
        Ok(list) if !list.is_empty() => list,
        _ => return 0,
    };

    let engine = ENGINE.get_or_init(|| {
        TunnelEngine::new(CORE_SECURITY_DEFAULTS).expect("Failed to boot Tokio runtime")
    });

    engine.start(tun_fd, nodes[0].clone());
    JNI_TRUE
}

#[unsafe(no_mangle)]
pub extern "system" fn Java_dev_kestrel_vpn_RustCore_stopTunnel(
    _env: JNIEnv,
    _class: JClass,
) {
    if let Some(engine) = ENGINE.get() {
        engine.stop();
    }
}
