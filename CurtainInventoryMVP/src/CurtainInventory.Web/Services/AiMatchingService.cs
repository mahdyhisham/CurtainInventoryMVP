using System.Net.Http.Headers;
using System.Text.Json;

namespace CurtainInventory.Web.Services;

public record AiMatch(string filename, string product_code, double similarity);
public record AiMatchResponse(bool success, List<AiMatch> matches, string? message);

public class AiMatchingService(HttpClient http)
{
    public async Task PrewarmAsync(
        IReadOnlyList<(string Code, string Name, string FullPath)> references,
        CancellationToken cancellationToken = default)
    {
        using var form = new MultipartFormDataContent();
        foreach (var item in references.Where(x => File.Exists(x.FullPath)))
        {
            var stream = File.OpenRead(item.FullPath);
            var content = new StreamContent(stream);
            content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
            form.Add(content, "references", item.Code + "|" + item.Name + "|" + Path.GetFileName(item.FullPath));
        }

        using var response = await http.PostAsync("index", form, cancellationToken);
        _ = await response.Content.ReadAsStringAsync(cancellationToken);
    }

    public async Task<AiMatchResponse> MatchAsync(
        IFormFile queryImage,
        IReadOnlyList<(string Code, string Name, string FullPath)> references,
        CancellationToken cancellationToken = default)
    {
        using var form = new MultipartFormDataContent();
        await using var queryStream = queryImage.OpenReadStream();
        var queryContent = new StreamContent(queryStream);
        queryContent.Headers.ContentType = new MediaTypeHeaderValue(queryImage.ContentType ?? "application/octet-stream");
        form.Add(queryContent, "query", queryImage.FileName);

        foreach (var item in references.Where(x => File.Exists(x.FullPath)))
        {
            var stream = File.OpenRead(item.FullPath);
            var content = new StreamContent(stream);
            content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
            form.Add(content, "references", item.Code + "|" + item.Name + "|" + Path.GetFileName(item.FullPath));
        }

        using var response = await http.PostAsync("match", form, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
            return new(false, [], $"خدمة الذكاء الاصطناعي غير متاحة أو حدث خطأ: {body}");
        return JsonSerializer.Deserialize<AiMatchResponse>(body,
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
            ?? new(false, [], "لم تصل نتيجة مفهومة من خدمة الذكاء الاصطناعي.");
    }
}
