using System.Collections.Generic;
using System.Threading.Tasks;
using SmartManagement.Core.services;

namespace SmartManagement.Service.services
{
    public class NoOpS3Service : Is3Service
    {
        public Task<string> GetDownloadUrlAsync(string s3Key)
        {
            return Task.FromResult(string.Empty);
        }

        public Task DeleteFileAsync(string fileKey)
        {
            return Task.CompletedTask;
        }

        public Task<string> GeneratePresignedUrlAsync(string fileName, string contentType)
        {
            return Task.FromResult(string.Empty);
        }

        public Task<List<string>> ExtractTextFromFileAsync(string fileName)
        {
            return Task.FromResult(new List<string>());
        }
    }
}
