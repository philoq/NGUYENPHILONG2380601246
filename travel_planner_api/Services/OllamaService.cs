using System.Net.Http.Json;
using System.Text.Json;

namespace TravelPlannerAPI.Services;

public sealed class OllamaService(HttpClient client, IConfiguration configuration)
{
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, SemaphoreSlim> Gates = new(StringComparer.OrdinalIgnoreCase);
    public async Task<string> GenerateAsync(string prompt, bool json = true, object? schema = null,int? maxTokens=null,int? timeoutSeconds=null)
    {
        var baseUrl = configuration["Ollama:BaseUrl"] ?? "http://127.0.0.1:11434";
        var model = configuration["Ollama:Model"] ?? "qwen2.5:7b";
        var gate = Gates.GetOrAdd(baseUrl.TrimEnd('/'), _ => new SemaphoreSlim(Math.Clamp(configuration.GetValue<int?>("Ollama:MaxConcurrentRequests") ?? 1, 1, 4)));
        if (!await gate.WaitAsync(0)) throw new AiBusyException();
        try
        {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(
            timeoutSeconds ?? configuration.GetValue<int?>("Ollama:TimeoutSeconds") ?? 300));
        try
        {
            using var response = await client.PostAsJsonAsync(baseUrl.TrimEnd('/') + "/api/generate", new
            {
                model,
                prompt,
                system = "Bạn là trợ lý du lịch Việt Nam. Trả lời bằng tiếng Việt, giữ nguyên tên khóa JSON. " +
                    "Chi phí là ước tính bằng VND cho cả nhóm. Không khẳng định giá, giờ mở cửa hay thời tiết là dữ liệu thực tế. " +
                    "Nếu không chắc tọa độ, trả latitude và longitude bằng null. " +
                    (json ? "Chỉ trả về một đối tượng JSON đúng cấu trúc được yêu cầu." : "Trả lời ngắn gọn bằng văn bản."),
                format = schema ?? (object)(json ? "json" : ""),
                stream = false,
                keep_alive = configuration["Ollama:KeepAlive"] ?? "30m",
                options = new { temperature = 0.1, num_predict = maxTokens ?? (json ? 8192 : 768) }
            }, timeout.Token);
            if (!response.IsSuccessStatusCode)
                throw new HttpRequestException(response.StatusCode == System.Net.HttpStatusCode.NotFound
                    ? $"Ollama chưa có model '{model}'. Kiểm tra bằng ollama list."
                    : $"Ollama trả lỗi HTTP {(int)response.StatusCode}.", null, response.StatusCode);
            using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(timeout.Token));
            if (!body.RootElement.TryGetProperty("response", out var value) || string.IsNullOrWhiteSpace(value.GetString()))
                throw new HttpRequestException("Ollama trả về nội dung rỗng. Vui lòng thử lại.");
            if (body.RootElement.TryGetProperty("done_reason", out var reason) && reason.GetString() == "length")
                throw new HttpRequestException("Lịch trình vượt giới hạn trả lời của model. Hãy thử ít ngày hơn.");
            var result = value.GetString()!;
            if (json)
            {
                using var parsed = JsonDocument.Parse(result);
                if (parsed.RootElement.ValueKind != JsonValueKind.Object)
                    throw new JsonException();
            }
            return result;
        }
        catch (OperationCanceledException)
        {
            throw new TimeoutException("Ollama xử lý quá lâu. Hãy thử lịch trình ít ngày hơn hoặc tăng Ollama:TimeoutSeconds.");
        }
        catch (HttpRequestException ex) when (ex.InnerException != null)
        {
            throw new HttpRequestException("Không kết nối được Ollama. Hãy mở Ollama và kiểm tra địa chỉ Ollama:BaseUrl.");
        }
        catch (JsonException) when (schema == null)
        {
            throw new HttpRequestException("Model trả dữ liệu chưa đúng cấu trúc JSON. Vui lòng tạo lại lịch trình.");
        }
        }
        finally { gate.Release(); }
    }
}
