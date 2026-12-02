namespace LenoShot.Services.Ocr;

/// <summary>Imagem em tons de cinza (um byte por pixel), pronta para o OCR.</summary>
public sealed record GrayImage(int Width, int Height, byte[] Pixels);

public sealed record OcrResult(string? Text, string? Error);

/// <summary>Motor de OCR. Fica atrás desta interface para poder trocar de motor sem mexer na tela.</summary>
public interface IOcrEngine
{
    /// <summary>Se o motor está instalado e pode ser usado.</summary>
    bool IsAvailable { get; }

    /// <summary>Texto de ajuda para instalar o motor quando ele não está disponível.</summary>
    string InstallHint { get; }

    Task<OcrResult> RecognizeAsync(GrayImage image, CancellationToken cancel = default);
}
