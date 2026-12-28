//! Một phiên WebSocket tới Gemini Live API, tách thành nửa gửi và nửa nhận.

use futures_util::stream::{SplitSink, SplitStream};
use futures_util::{SinkExt, StreamExt};
use tokio::net::TcpStream;
use tokio_tungstenite::tungstenite::protocol::frame::coding::CloseCode;
use tokio_tungstenite::tungstenite::protocol::CloseFrame;
use tokio_tungstenite::tungstenite::Message;
use tokio_tungstenite::{MaybeTlsStream, WebSocketStream};

use crate::protocol::{self, ServerEvent};

type Ws = WebSocketStream<MaybeTlsStream<TcpStream>>;

pub struct SessionTx {
    sink: SplitSink<Ws, Message>,
}

pub struct SessionRx {
    stream: SplitStream<Ws>,
    close_reason: String,
}

/// Bắt tay, gửi setup, rồi tách đôi. Thông điệp lỗi không bao giờ chứa key (URL mang `?key=`).
pub async fn open(api_key: &str, setup_json: String) -> Result<(SessionTx, SessionRx), String> {
    let hide = |e: &dyn std::fmt::Display| {
        let text = e.to_string();
        if api_key.is_empty() { text } else { text.replace(api_key, "***") }
    };
    let (ws, _) = tokio_tungstenite::connect_async(protocol::build_url(api_key))
        .await
        .map_err(|e| hide(&e))?;
    let (mut sink, stream) = ws.split();
    sink.send(Message::Text(setup_json.into())).await.map_err(|e| hide(&e))?;
    Ok((SessionTx { sink }, SessionRx { stream, close_reason: String::new() }))
}

impl SessionTx {
    pub async fn send_audio(&mut self, pcm16: &[u8]) -> Result<(), String> {
        self.sink
            .send(Message::Text(protocol::audio_chunk(pcm16).into()))
            .await
            .map_err(|e| e.to_string())
    }

    /// Gửi frame Close rồi trả về NGAY, không chờ peer: câu trả lời chỉ đến qua vòng nhận, chờ nó
    /// ở đây trong khi vòng nhận đang chờ mình là khoá chéo (spike C# đã treo 4 phút vì đúng lỗi này).
    pub async fn close(&mut self, log: &dyn Fn(&str)) {
        let frame = CloseFrame { code: CloseCode::Normal, reason: "xong".into() };
        if let Err(e) = self.sink.send(Message::Close(Some(frame))).await {
            log(&format!("Không đóng được phiên cho tử tế: {e}"));
        }
    }
}

impl SessionRx {
    /// Sự kiện kế tiếp, hoặc None khi phiên kết thúc (đã ghi lý do vào `close_reason`).
    pub async fn next(&mut self, log: &dyn Fn(&str)) -> Option<ServerEvent> {
        loop {
            let text = match self.stream.next().await? {
                Ok(Message::Text(t)) => t.to_string(),
                // Server đôi khi gửi JSON trong frame nhị phân.
                Ok(Message::Binary(b)) => String::from_utf8_lossy(&b).into_owned(),
                Ok(Message::Close(frame)) => {
                    // Im lặng ở đây là cách nhanh nhất để mất cả buổi: lỗi xác thực và lỗi hình
                    // dạng setup đều chỉ hiện ra dưới dạng close frame.
                    self.close_reason = match frame {
                        Some(f) => format!("{} {:?} — {}", u16::from(f.code), f.code, f.reason),
                        None => "không có mã đóng".into(),
                    };
                    log(&format!("Server đóng phiên: {}", self.close_reason));
                    return None;
                }
                Ok(_) => continue, // ping/pong: tungstenite tự trả lời
                Err(e) => {
                    log(&format!("WebSocket lỗi khi nhận: {e}"));
                    return None;
                }
            };
            match protocol::parse(&text) {
                Ok(ev) => return Some(ev),
                // Một frame hỏng không được giết cả phiên họp.
                Err(e) => log(&format!("Bỏ qua một frame không đọc được: {e}")),
            }
        }
    }

    pub fn close_reason(&self) -> &str {
        &self.close_reason
    }
}
