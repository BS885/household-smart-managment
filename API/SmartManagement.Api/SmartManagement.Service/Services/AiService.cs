using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using SmartManagement.Core.services;

namespace SmartManagement.Service.Services
{
    public class AiService : IAiService
    {
        private readonly HttpClient _httpClient;
        private readonly string _apiKey;
        private readonly string _apiUrl;
        private readonly string _model;
        private readonly ICategoryService _categoryService;

        public AiService(
            IHttpClientFactory httpClientFactory,
            IConfiguration configuration,
            ICategoryService categoryService)
        {
            _httpClient = httpClientFactory.CreateClient();
            _apiKey = configuration["AISettings:ApiKey"] ?? string.Empty;
            _apiUrl = configuration["AISettings:ApiUrl"] ?? string.Empty;
            _model = configuration["AISettings:Model"] ?? string.Empty;
            _categoryService = categoryService;

            if (string.IsNullOrWhiteSpace(_apiKey) || string.IsNullOrWhiteSpace(_apiUrl) || string.IsNullOrWhiteSpace(_model))
            {
                Console.WriteLine($"API key: {_apiKey} ,URL: {_apiUrl} ,model: {_model} ");
                throw new ArgumentException("AI configuration is missing required values (API key, URL, or model).");
            }
        }

        public async Task<string> GetCategoryFromDescription(string description, string type)
        {
            var categoryList = await _categoryService.GetAllCategoriesListNameAsync(type);

            var body = new
            {
                model = _model,
                messages = new[]
         {
                    new {
                        role = "system",
                        content = "אתה עוזר קטלוג. ענה אך ורק בשם קטגוריה אחד או שניים מהרשימה הנתונה. אל תסביר, אל תוסיף כלום. החזר את שם הקטגוריה בלבד."
                    },
                    new {
                        role = "user",
                        content =
                            $"This is a description of an {type}: \"{description}\". " +
                            $"From the following list of Hebrew categories: {string.Join(", ", categoryList)} — " +
                            $"respond **only** with the most fitting category name from the list, " +
                            $"in Hebrew, without any explanation, and no more than two words. Return only the category name."
                    }
                }
            };

            var requestJson = JsonSerializer.Serialize(body);
            var content = new StringContent(requestJson, Encoding.UTF8, "application/json");

            var request = new HttpRequestMessage(HttpMethod.Post, _apiUrl)
            {
                Content = content
            };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _apiKey);

            try
            {
                var response = await _httpClient.SendAsync(request);
                response.EnsureSuccessStatusCode();

                var responseString = await response.Content.ReadAsStringAsync();
                var trimmedResponse = responseString.Trim();

                if (string.IsNullOrWhiteSpace(trimmedResponse))
                    throw new Exception("Empty response from AI service.");

                string category = ExtractCleanContent(trimmedResponse);
                Console.WriteLine("category after ExtractCleanContent: " + category);
                return category;
            }
            catch (Exception ex)
            {
                throw new Exception($"Error communicating with AI API: {ex.Message}");
            }
        }

        private string ExtractCleanContent(string responseString)
        {
            using JsonDocument doc = JsonDocument.Parse(responseString);
            var root = doc.RootElement;

            if (!root.TryGetProperty("choices", out JsonElement choices) ||
                choices.GetArrayLength() == 0 ||
                !choices[0].TryGetProperty("message", out JsonElement message) ||
                !message.TryGetProperty("content", out JsonElement contentElement))
            {
                throw new Exception("Unexpected response format from AI.");
            }

            string? content = contentElement.GetString();
            if (string.IsNullOrWhiteSpace(content))
            {
                throw new Exception("AI response content was empty.");
            }

            var lines = content
                .Split('\n')
                .Where(line => !string.IsNullOrWhiteSpace(line))
                .ToList();

            return lines.LastOrDefault()?.Trim() ?? string.Empty;
        }
    }
}

