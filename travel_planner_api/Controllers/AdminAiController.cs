using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TravelPlannerAPI.Services;
namespace TravelPlannerAPI.Controllers;

[ApiController,Authorize,Route("api/admin/ai")]
public sealed class AdminAiController(CatalogAccess access,IConfiguration config):ControllerBase
{
    [HttpGet("configuration")]
    public IActionResult Configuration()
    {
        access.RequireEditor();
        var ollama = string.Equals(config["AI:Provider"], "Ollama", StringComparison.OrdinalIgnoreCase);
        return Ok(new { Provider = ollama ? "Ollama" : "Gemini",
            Model = ollama ? config["Ollama:Model"] ?? "qwen2.5:7b" : config["Gemini:Model"] ?? GeminiService.DefaultGeminiModel,
            Configured = ollama ? !string.IsNullOrWhiteSpace(config["Ollama:BaseUrl"]) : !string.IsNullOrWhiteSpace(config["Gemini:ApiKey"]),
            TimeoutSeconds = ollama ? config.GetValue("Ollama:TimeoutSeconds", 300) : Math.Clamp(config.GetValue("Gemini:TimeoutSeconds", 45), 5, 180),
            Runtime="api",LiveConnectionChecked=false,AutomaticKnowledgeApproval=false});
    }
}
