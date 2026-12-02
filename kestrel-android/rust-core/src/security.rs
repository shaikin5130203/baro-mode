use std::net::IpAddr;
use url::Url;
use zeroize::{Zeroize, ZeroizeOnDrop};

#[derive(Debug, Clone, Copy)]
pub struct SecurityConfig {
    pub strict_tls_verify: bool,
    pub block_insecure_nodes: bool,
    pub dns_over_https: bool,
    pub kill_switch: bool,
}

#[derive(Clone, Zeroize, ZeroizeOnDrop)]
pub struct SecretString(String);

impl SecretString {
    pub fn new(value: String) -> Self {
        Self(value)
    }

    pub fn expose(&self) -> &str {
        &self.0
    }
}

#[derive(Debug, thiserror::Error)]
pub enum SecurityError {
    #[error("Only HTTPS subscription endpoints are permitted")]
    InsecureScheme,
    #[error("Blocked loopback or private network target")]
    BlockedPrivateTarget,
    #[error("Node rejected because allowInsecure is enabled")]
    InsecureNodeRejected,
    #[error("Malformed URL")]
    InvalidUrl,
}

pub fn validate_subscription_url(raw: &str) -> Result<Url, SecurityError> {
    let parsed = Url::parse(raw.trim()).map_err(|_| SecurityError::InvalidUrl)?;
    if parsed.scheme() != "https" {
        return Err(SecurityError::InsecureScheme);
    }
    if !parsed.username().is_empty() || parsed.password().is_some() {
        return Err(SecurityError::InvalidUrl);
    }

    let host = parsed.host_str().ok_or(SecurityError::InvalidUrl)?;
    let lower = host.to_ascii_lowercase();
    if lower == "localhost" || lower.ends_with(".local") || lower.ends_with(".internal") {
        return Err(SecurityError::BlockedPrivateTarget);
    }

    if let Ok(ip) = lower.trim_matches(|c| c == '[' || c == ']').parse::<IpAddr>() {
        if is_non_public_ip(ip) {
            return Err(SecurityError::BlockedPrivateTarget);
        }
    }

    Ok(parsed)
}

pub fn is_non_public_ip(ip: IpAddr) -> bool {
    match ip {
        IpAddr::V4(v4) => {
            v4.is_loopback()
                || v4.is_private()
                || v4.is_link_local()
                || v4.is_unspecified()
                || v4.is_multicast()
                || v4.octets()[0] == 100 && (v4.octets()[1] & 0b1100_0000) == 64
        }
        IpAddr::V6(v6) => {
            v6.is_loopback()
                || v6.is_unspecified()
                || v6.is_multicast()
                || (v6.segments()[0] & 0xfe00) == 0xfc00
                || (v6.segments()[0] & 0xffc0) == 0xfe80
        }
    }
}

pub fn build_rustls_client_config() -> rustls::ClientConfig {
    let mut root_store = rustls::RootCertStore::empty();
    root_store.extend(webpki_roots::TLS_SERVER_ROOTS.iter().cloned());

    rustls::ClientConfig::builder()
        .with_root_certificates(root_store)
        .with_no_client_auth()
}
