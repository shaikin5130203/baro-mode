use crate::security::{SecretString, SecurityConfig, SecurityError};
use base64::{engine::general_purpose, Engine as _};
use url::Url;

#[derive(Debug, Clone, PartialEq, Eq)]
pub enum Protocol {
    Vless,
    Hysteria2,
    Trojan,
    Vmess,
    Shadowsocks,
}

#[derive(Clone)]
pub struct ProxyNode {
    pub name: String,
    pub protocol: Protocol,
    pub host: String,
    pub port: u16,
    pub sni: String,
    pub credential: SecretString,
    pub allow_insecure: bool,
}

pub fn parse_subscription(raw: &str, cfg: &SecurityConfig) -> Result<Vec<ProxyNode>, SecurityError> {
    let trimmed = raw.trim();
    let decoded = if trimmed.contains("://") {
        trimmed.to_string()
    } else {
        let bytes = general_purpose::STANDARD
            .decode(trimmed)
            .map_err(|_| SecurityError::InvalidUrl)?;
        String::from_utf8(bytes).map_err(|_| SecurityError::InvalidUrl)?
    };

    let mut nodes = Vec::new();
    for line in decoded.lines().map(str::trim).filter(|l| !l.is_empty() && !l.starts_with('#')) {
        if let Some(node) = parse_line(line) {
            if cfg.block_insecure_nodes && node.allow_insecure {
                continue;
            }
            nodes.push(node);
        }
    }
    Ok(nodes)
}

fn parse_line(line: &str) -> Option<ProxyNode> {
    let url = Url::parse(line).ok()?;
    let protocol = match url.scheme() {
        "vless" => Protocol::Vless,
        "hy2" | "hysteria2" => Protocol::Hysteria2,
        "trojan" => Protocol::Trojan,
        "vmess" => Protocol::Vmess,
        "ss" => Protocol::Shadowsocks,
        _ => return None,
    };

    let host = url.host_str()?.to_string();
    let port = url.port().unwrap_or(443);
    let mut allow_insecure = false;
    let mut sni = host.clone();

    for (k, v) in url.query_pairs() {
        match k.as_ref() {
            "allowInsecure" | "insecure" if v == "1" || v == "true" => allow_insecure = true,
            "sni" | "peer" if !v.is_empty() => sni = v.into_owned(),
            _ => {}
        }
    }

    let name = url.fragment().unwrap_or(&host).to_string();
    let credential = SecretString::new(url.username().to_string());

    Some(ProxyNode {
        name,
        protocol,
        host,
        port,
        sni,
        credential,
        allow_insecure,
    })
}
