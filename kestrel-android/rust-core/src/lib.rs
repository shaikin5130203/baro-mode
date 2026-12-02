#![deny(unsafe_code)]

pub mod security;
pub mod subscription;
pub mod tunnel;

#[allow(unsafe_code)]
pub mod jni_bridge;

pub use security::{SecurityConfig, SecretString};
pub use subscription::{parse_subscription, ProxyNode, Protocol};
pub use tunnel::{TunnelEngine, TunnelStats};

pub const CORE_SECURITY_DEFAULTS: SecurityConfig = SecurityConfig {
    strict_tls_verify: true,
    block_insecure_nodes: true,
    dns_over_https: true,
    kill_switch: true,
};
