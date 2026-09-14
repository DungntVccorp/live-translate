using System.Net.WebSockets;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using LiveTranslate.Core;

namespace LiveTranslate.Net;

/// <summary>Một phiên WebSocket tới Gemini Live API.</summary>
public sealed class LiveSession : IAsyncDisposable
{
    private const string Endpoint =
        "wss://generativelanguage.googleapis.com/ws/"
        + "google.ai.generativelanguage.v1beta.GenerativeService.BidiGenerateContent";

    private const int ReceiveBufferBytes = 64 * 1024;

    private readonly ClientWebSocket _ws;
    private readonly Action<string> _log;

    private LiveSession(ClientWebSocket ws, Action<string> log)
    {
        _ws = ws;
        _log = log;
    }

    /// <summary>
    /// API key luôn đi qua <c>?key=</c>.
    /// </summary>
    /// <remarks>
    /// KHÔNG đoán dạng key theo tiền tố: AI Studio phát cả key dạng <c>AIza…</c> lẫn dạng
    /// <c>AQ.A…</c>. Đẩy dạng thứ hai vào <c>?access_token=</c> thì server trả
    /// <c>1008 — Method doesn't allow unregistered callers</c>. <c>?access_token=</c> chỉ
    /// dành cho ephemeral token, thứ app này không dùng.
    /// </remarks>
    public static string BuildUrl(string apiKey) => $"{Endpoint}?key={Uri.EscapeDataString(apiKey)}";

    public WebSocketState State => _ws.State;

    public string CloseReason =>
        $"{(int?)_ws.CloseStatus} {_ws.CloseStatus} — {_ws.CloseStatusDescription}";

    public static async Task<LiveSession> OpenAsync(
        string apiKey, string setupJson, Action<string> log, CancellationToken ct)
    {
        var ws = new ClientWebSocket();
        await ws.ConnectAsync(new Uri(BuildUrl(apiKey)), ct).ConfigureAwait(false);

        var session = new LiveSession(ws, log);
        await session.SendTextAsync(setupJson, ct).ConfigureAwait(false);
        return session;
    }

    public Task SendAudioAsync(byte[] pcm16, int count, CancellationToken ct) =>
        SendTextAsync(LiveMessages.AudioChunk(pcm16, count), ct);

    public async IAsyncEnumerable<ServerEvent> ReceiveAsync(
        [EnumeratorCancellation] CancellationToken ct)
    {
        var frame = new byte[ReceiveBufferBytes];
        using var accumulator = new MemoryStream();

        while (_ws.State == WebSocketState.Open)
        {
            WebSocketReceiveResult received;
            try
            {
                received = await _ws.ReceiveAsync(frame, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                yield break;
            }
            catch (WebSocketException ex)
            {
                _log($"WebSocket lỗi khi nhận: {ex.Message}");
                yield break;
            }

            if (received.MessageType == WebSocketMessageType.Close)
            {
                // Im lặng ở đây là cách nhanh nhất để mất cả buổi: lỗi xác thực và lỗi hình
                // dạng setup đều hiện ra dưới dạng close frame, không phải exception.
                _log($"Server đóng phiên: {CloseReason}");
                yield break;
            }

            accumulator.Write(frame, 0, received.Count);
            if (!received.EndOfMessage) continue;   // một tin nhắn có thể bị cắt qua nhiều frame

            var text = Encoding.UTF8.GetString(accumulator.ToArray());
            accumulator.SetLength(0);

            ServerEvent parsed;
            try
            {
                parsed = LiveMessages.Parse(text);
            }
            catch (JsonException ex)
            {
                // Một frame hỏng không được giết cả phiên họp. LiveMessages.Parse nói thật về
                // dữ liệu hỏng; quyết định đi tiếp là của chỗ này.
                _log($"Bỏ qua một frame không đọc được: {ex.Message}");
                continue;
            }

            yield return parsed;
        }
    }

    /// <summary>
    /// Gửi frame đóng rồi trả về ngay, không chờ peer.
    /// </summary>
    /// <remarks>
    /// <c>CloseOutputAsync</c> chứ KHÔNG phải <c>CloseAsync</c>: <c>CloseAsync</c> chờ peer trả
    /// lời, mà câu trả lời chỉ đến qua vòng nhận — chờ nó trong khi vòng nhận đang chờ mình là
    /// khoá chéo. Ở đây vòng nhận sẽ thấy frame Close và tự kết thúc. Spike đã mắc đúng lỗi
    /// này và treo 4 phút.
    /// </remarks>
    public async Task CloseAsync(CancellationToken ct)
    {
        if (_ws.State != WebSocketState.Open) return;

        try
        {
            await _ws.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "xong", ct)
                     .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is WebSocketException or OperationCanceledException)
        {
            // Phiên đang chết dở thì cũng chẳng còn gì để đóng cho tử tế.
            _log($"Không đóng được phiên cho tử tế: {ex.Message}");
        }
    }

    private async Task SendTextAsync(string json, CancellationToken ct) =>
        await _ws.SendAsync(Encoding.UTF8.GetBytes(json), WebSocketMessageType.Text,
                            endOfMessage: true, ct).ConfigureAwait(false);

    public async ValueTask DisposeAsync()
    {
        await CloseAsync(CancellationToken.None).ConfigureAwait(false);
        _ws.Dispose();
    }
}
