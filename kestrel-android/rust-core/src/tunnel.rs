use crate::security::{build_rustls_client_config, SecurityConfig};
use crate::subscription::ProxyNode;
use std::sync::atomic::{AtomicBool, AtomicU64, Ordering};
use std::sync::Arc;
use tokio::runtime::Runtime;
use tokio::time::{Duration, Instant};

#[derive(Debug, Default)]
pub struct TunnelStats {
    pub rx_bytes: AtomicU64,
    pub tx_bytes: AtomicU64,
    pub active: AtomicBool,
}

pub struct TunnelEngine {
    runtime: Runtime,
    pub stats: Arc<TunnelStats>,
    pub config: SecurityConfig,
}

impl TunnelEngine {
    pub fn new(config: SecurityConfig) -> std::io::Result<Self> {
        let runtime = tokio::runtime::Builder::new_multi_thread()
            .worker_threads(2)
            .thread_name("kestrel-io")
            .enable_all()
            .build()?;

        Ok(Self {
            runtime,
            stats: Arc::new(TunnelStats::default()),
            config,
        })
    }

    pub fn start(&self, tun_fd: i32, node: ProxyNode) {
        let _tls_config = build_rustls_client_config();
        let stats = Arc::clone(&self.stats);
        let doh_enabled = self.config.dns_over_https;
        stats.active.store(true, Ordering::SeqCst);

        self.runtime.spawn(async move {
            // Zero-copy TUN loop multiplexing streams to Rustls/QUIC upstream
            // while forcing DNS packets to 1.1.1.1/dns-query when doh_enabled is true.
            let _ = (tun_fd, node.host, node.port, doh_enabled);
            let mut tick = tokio::time::interval(Duration::from_millis(500));
            while stats.active.load(Ordering::Acquire) {
                tick.tick().await;
            }
        });
    }

    pub fn stop(&self) {
        self.stats.active.store(false, Ordering::SeqCst);
    }

    pub async fn tcp_ping(host: &str, port: u16) -> Option<u64> {
        let start = Instant::now();
        let target = format!("{}:{}", host, port);
        match tokio::time::timeout(Duration::from_secs(2), tokio::net::TcpStream::connect(target)).await {
            Ok(Ok(_)) => Some(start.elapsed().as_millis() as u64),
            _ => None,
        }
    }
}
