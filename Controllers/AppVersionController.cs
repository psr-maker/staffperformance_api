
using Amazon.S3;
using Amazon.S3.Model;
using Microsoft.AspNetCore.Mvc;
using System.Text.Json;

namespace staff.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class AppVersionController : ControllerBase
    {
        private readonly IAmazonS3 _s3;
        private readonly IConfiguration _configuration;

        public AppVersionController(
            IAmazonS3 s3,
            IConfiguration configuration)
        {
            _s3 = s3;
            _configuration = configuration;
        }

        [HttpGet]
        public async Task<IActionResult> GetVersion()
        {
            try
            {
                var bucketName =
                    _configuration["AwsS3:BucketName"];

                var versionFileKey =
                    _configuration["AwsS3:VersionFileKey"];

                if (string.IsNullOrEmpty(bucketName) ||
                    string.IsNullOrEmpty(versionFileKey))
                {
                    return StatusCode(500, "S3 configuration missing.");
                }

                using var response = await _s3.GetObjectAsync(
                    bucketName,
                    versionFileKey
                );

                using var reader = new StreamReader(response.ResponseStream);

                var json = await reader.ReadToEndAsync();

                using var document = JsonDocument.Parse(json);

                var root = document.RootElement;

                var latestVersion =
                    root.GetProperty("latestVersion").GetString();

                var forceUpdate =
                    root.GetProperty("forceUpdate").GetBoolean();

                var message =
                    root.GetProperty("message").GetString();

                var apkKey =
                    root.GetProperty("apkKey").GetString();

                if (string.IsNullOrWhiteSpace(apkKey))
                {
                    return StatusCode(500, "APK file key missing.");
                }

                var downloadUrl = _s3.GetPreSignedURL(
                    new GetPreSignedUrlRequest
                    {
                        BucketName = bucketName,
                        Key = apkKey,
                        Expires = DateTime.UtcNow.AddMinutes(15),
                        Verb = HttpVerb.GET
                    }
                );

                return Ok(new
                {
                    latestVersion,
                    downloadUrl,
                    forceUpdate,
                    message
                });
            }
            catch (Exception ex)
            {
                Console.WriteLine($"App version error: {ex}");
                return StatusCode(
                    500,
                    "Unable to retrieve WorkPulse app version."
                );
            }
        }
    }
}
