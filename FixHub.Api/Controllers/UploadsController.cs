using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using FixHub.Api.Common;
using FixHub.Api.Services;
using Microsoft.AspNetCore.RateLimiting;

namespace FixHub.Api.Controllers;

[ApiController]
[Route("api/performer/uploads")]
[Route("api/uploads")]
[Authorize(Roles = "Client,Performer")]
public class UploadsController : ControllerBase
{
    private const long MaxBytes = 5 * 1024 * 1024;

    private static readonly byte[] PngSignature = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };

    private readonly IWebHostEnvironment _env;

    public UploadsController(IWebHostEnvironment env)
    {
        _env = env;
    }

    // Загрузка фото услуги: только JPG и PNG до 5 МБ. Возвращает адрес, который кладём в PhotoUrl услуги
    [HttpPost]
    [RequestSizeLimit(MaxBytes + 1024 * 1024)]
    [EnableRateLimiting(RateLimits.Upload)]
    public async Task<ActionResult<UploadResultDto>> Upload(IFormFile file)
    {
        if (file == null || file.Length == 0)
            return BadRequest(new { error = "Файл не выбран" });

        if (file.Length > MaxBytes)
            return BadRequest(new { error = "Файл больше 5 МБ" });

        // файл небольшой (до 5 МБ): читаем целиком, чтобы проверить и очистить его перед сохранением
        byte[] data;
        await using (var stream = file.OpenReadStream())
        await using (var buffer = new MemoryStream((int)file.Length))
        {
            await stream.CopyToAsync(buffer);
            data = buffer.ToArray();
        }

        // Тип определяем по первым байтам файла, а не по имени и заголовку: их легко подделать
        string? extension = null;
        if (data.Length >= 3 && data[0] == 0xFF && data[1] == 0xD8 && data[2] == 0xFF)
            extension = ".jpg";
        else if (data.Length >= 8 && data.AsSpan(0, 8).SequenceEqual(PngSignature))
            extension = ".png";

        if (extension == null)
            return BadRequest(new { error = "Подходят только файлы JPG и PNG" });

        // Убираем метаданные (координаты съёмки, модель телефона): фото отдаётся всем без входа
        var clean = ImageSanitizer.Clean(data, extension);
        if (clean == null)
            return BadRequest(new { error = "Файл повреждён или не является изображением" });

        var directory = Path.Combine(_env.ContentRootPath, "uploads");
        Directory.CreateDirectory(directory);

        // Имя генерируем сами, чтобы исходное имя файла не попало на диск
        var fileName = $"{Guid.NewGuid():N}{extension}";
        await System.IO.File.WriteAllBytesAsync(Path.Combine(directory, fileName), clean);

        return Ok(new UploadResultDto { Url = $"/uploads/{fileName}" });
    }
}

public class UploadResultDto
{
    public string Url { get; set; } = null!;
}
