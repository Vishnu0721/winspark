using WinSpark.Domain.Models.Vision;

namespace WinSpark.Domain.Interfaces.Vision;

public interface IOcrService
{
    Task<OcrExtractionResult> ExtractTextAsync(byte[] imageBytes, CancellationToken cancellationToken = default);
    Task<OcrExtractionResult> ExtractRegionsAsync(byte[] imageBytes, CancellationToken cancellationToken = default);
    Task<OcrExtractionResult> ExtractWindowAsync(long windowHandle, CancellationToken cancellationToken = default);
    Task<OcrExtractionResult> ExtractAreaAsync(long windowHandle, CaptureRegion region, CancellationToken cancellationToken = default);
}
