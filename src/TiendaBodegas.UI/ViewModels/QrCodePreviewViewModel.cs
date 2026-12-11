using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TiendaBodegas.Application.DTOs;
using TiendaBodegas.Application.Interfaces;
using TiendaBodegas.UI.Services;

namespace TiendaBodegas.UI.ViewModels;

/// <summary>
/// Modal ViewModel for previewing, saving (PNG), copying, and printing (80 mm) product, dispatch-confirmation,
/// movement-ticket, and custom normal QR codes.
/// </summary>
public partial class QrCodePreviewViewModel : ObservableObject
{
    private readonly IQrCodeService _qrCodeService;
    private readonly IDialogService _dialogService;
    private readonly IPrinterService? _printerService;
    private readonly ISettingsService? _settingsService;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasQrArtifact))]
    [NotifyPropertyChangedFor(nameof(HasNoQrArtifact))]
    [NotifyPropertyChangedFor(nameof(QrPngBytes))]
    [NotifyPropertyChangedFor(nameof(QrTitle))]
    [NotifyPropertyChangedFor(nameof(QrSubtitle))]
    [NotifyPropertyChangedFor(nameof(QrPayload))]
    [NotifyPropertyChangedFor(nameof(VerificationCode))]
    [NotifyPropertyChangedFor(nameof(HasVerificationCode))]
    [NotifyPropertyChangedFor(nameof(GuideHeading))]
    [NotifyPropertyChangedFor(nameof(GuideDescription))]
    [NotifyPropertyChangedFor(nameof(GuideSteps))]
    private QrCodeArtifactDto? _currentArtifact;

    [ObservableProperty]
    private bool _isCustomMode;

    [ObservableProperty]
    private string _windowTitle = "Código QR";

    [ObservableProperty]
    private string _customTitle = string.Empty;

    [ObservableProperty]
    private string _customContent = string.Empty;

    [ObservableProperty]
    private string _statusMessage = string.Empty;

    [ObservableProperty]
    private bool _isErrorMessage;

    /// <summary>Raised when the modal requests closure.</summary>
    public event Action? RequestClose;

    /// <summary>Raised whenever a QR artifact is generated so the preview view can play an opening reveal.</summary>
    public event Action? ArtifactGenerated;

    /// <summary>Gets whether a generated QR artifact is currently available to preview or export.</summary>
    public bool HasQrArtifact => CurrentArtifact != null && CurrentArtifact.PngBytes.Length > 0;

    /// <summary>Gets whether no QR artifact has been generated yet (empty state in custom mode).</summary>
    public bool HasNoQrArtifact => !HasQrArtifact;

    /// <summary>Gets the PNG bytes rendered by the QR preview image.</summary>
    public byte[]? QrPngBytes => CurrentArtifact?.PngBytes;

    /// <summary>Gets the active QR title.</summary>
    public string QrTitle => CurrentArtifact?.Title ?? "Generador de código QR";

    /// <summary>Gets the active QR subtitle.</summary>
    public string QrSubtitle => CurrentArtifact?.Subtitle ?? "Ingresa un enlace, número de WhatsApp o texto para generar un QR";

    /// <summary>Gets the raw encoded QR payload string.</summary>
    public string QrPayload => CurrentArtifact?.Payload ?? string.Empty;

    /// <summary>Gets the 6-character fallback verification code when applicable.</summary>
    public string VerificationCode => CurrentArtifact?.VerificationCode ?? string.Empty;

    /// <summary>Gets whether the active QR includes a confirmation verification code.</summary>
    public bool HasVerificationCode => CurrentArtifact?.HasVerificationCode == true;

    /// <summary>Gets whether 80 mm thermal label printing is available.</summary>
    public bool CanPrintLabel => _printerService != null;

    /// <summary>Gets a plain-Spanish heading introducing the QR usage guide.</summary>
    public string GuideHeading => ResolveQrKind() switch
    {
        "PRD" => "¿Para qué sirve este código QR del producto?",
        "ENV" => "¿Para qué sirve este código QR de confirmación de envío?",
        "MOV" => "¿Para qué sirve este código QR del comprobante?",
        _ => "¿Qué es un código QR y cómo se usa?"
    };

    /// <summary>Gets a detailed, jargon-free Spanish explanation tailored to the current QR type.</summary>
    public string GuideDescription => ResolveQrKind() switch
    {
        "PRD" => "Este cuadro blanco y negro funciona como una etiqueta digital única para este producto. Puede imprimirlo en papel de 80 mm o guardarlo como imagen para pegarlo en la estantería o en la caja. Al apuntarlo con un lector o cámara, el sistema reconocerá el producto y su código SKU al instante sin tener que escribirlo a mano.",
        "ENV" => "Este código sirve como sello de verificación de entrega autenticado con la clave de esta tienda. Al imprimir el ticket de envío de 80 mm, el cuadro QR sale impreso junto con un código de verificación de 16 caracteres. Cuando el pedido llegue al cliente, se puede escanear el QR o dictar ese código para comprobar que el paquete es auténtico y corresponde a esta orden.",
        "MOV" => "Este código respalda este recibo de venta o entrada de mercancía con autenticación HMAC-SHA256. Sale impreso al final del ticket de 80 mm junto con un código de verificación de 16 caracteres para confirmar que el comprobante fue emitido por la tienda en caso de revisión, cambio o garantía.",
        _ => "Un código QR permite abrir un enlace o mostrar un mensaje solo apuntando la cámara de cualquier celular, sin tener que escribir direcciones largas. Escriba abajo un título y el enlace o texto (por ejemplo, el WhatsApp de la tienda o un enlace de catálogo) y pulse Generar QR."
    };

    /// <summary>Gets concise step-by-step instructions written in clear everyday Spanish.</summary>
    public IReadOnlyList<string> GuideSteps => ResolveQrKind() switch
    {
        "PRD" => new[]
        {
            "1. Pulse 'Imprimir 80 mm' para sacar la etiqueta o 'Guardar PNG' para guardarla en su computador.",
            "2. Pegue la etiqueta en un lugar visible y plano del producto o estantería, sin doblar el cuadro.",
            "3. Para verificar que funciona, abra la cámara de cualquier celular y apunte hacia el cuadro blanco y negro."
        },
        "ENV" => new[]
        {
            "1. Al imprimir el ticket de envío de 80 mm desde la pestaña Envíos, este QR se incluye automáticamente.",
            "2. Entregue el ticket junto con el paquete; quien recibe o reparte puede escanear el cuadro con la cámara del celular.",
            "3. Si el papel se arruga o no se deja leer, dicte o revise el Código de verificación de 16 caracteres resaltado arriba."
        },
        "MOV" => new[]
        {
            "1. Al imprimir el ticket de venta en 80 mm, este QR aparece al final del recibo automáticamente.",
            "2. Puede guardar una copia en imagen con 'Guardar PNG' si necesita enviarla por WhatsApp al cliente.",
            "3. El código de 16 caracteres sirve como respaldo manual si el papel térmico se dobla o se desgasta."
        },
        _ => new[]
        {
            "1. Escriba un título fácil de recordar (por ejemplo, 'WhatsApp de la tienda') y pegue abajo el enlace o mensaje.",
            "2. Pulse 'Generar QR'. El cuadro aparecerá en pantalla listo para probar con la cámara de su celular.",
            "3. Use 'Guardar PNG' para compartir la imagen o 'Imprimir 80 mm' para pegarlo en el mostrador."
        }
    };

    private string ResolveQrKind()
    {
        var payload = CurrentArtifact?.Payload ?? string.Empty;
        if (payload.StartsWith("SF:PRD|", StringComparison.OrdinalIgnoreCase))
            return "PRD";
        if (payload.StartsWith("SF:ENV|", StringComparison.OrdinalIgnoreCase))
            return "ENV";
        if (payload.StartsWith("SF:MOV|", StringComparison.OrdinalIgnoreCase))
            return "MOV";
        return "CUSTOM";
    }

    /// <summary>
    /// Initializes a new instance of <see cref="QrCodePreviewViewModel"/>.
    /// Pass <paramref name="initialArtifact"/> for product/dispatch/movement preview, or <c>null</c> to open in custom QR mode.
    /// </summary>
    public QrCodePreviewViewModel(
        IQrCodeService qrCodeService,
        IDialogService dialogService,
        QrCodeArtifactDto? initialArtifact = null,
        IPrinterService? printerService = null,
        ISettingsService? settingsService = null,
        string? windowTitle = null)
    {
        _qrCodeService = qrCodeService;
        _dialogService = dialogService;
        _printerService = printerService;
        _settingsService = settingsService;
        _currentArtifact = initialArtifact;
        _isCustomMode = initialArtifact == null;
        _windowTitle = string.IsNullOrWhiteSpace(windowTitle)
            ? (initialArtifact == null ? "Generar código QR" : "Código QR")
            : windowTitle.Trim();
    }

    /// <summary>
    /// Generates a normal custom QR code from <see cref="CustomTitle"/> and <see cref="CustomContent"/>.
    /// </summary>
    [RelayCommand]
    public void GenerateCustomQr()
    {
        ClearStatus();
        try
        {
            CurrentArtifact = _qrCodeService.CreateCustomQr(CustomTitle, CustomContent);
            SetSuccessStatus("Código QR generado correctamente.");
            ArtifactGenerated?.Invoke();
        }
        catch (ArgumentException ex)
        {
            SetErrorStatus(ex.Message);
        }
    }

    /// <summary>
    /// Saves the active QR code PNG image to a user-selected file path.
    /// </summary>
    [RelayCommand]
    public void SavePng()
    {
        ClearStatus();
        if (CurrentArtifact == null)
        {
            SetErrorStatus("Primero genera un código QR para guardar la imagen.");
            return;
        }

        var path = _dialogService.ShowSaveFileDialog(
            CurrentArtifact.SuggestedFileName,
            "Imagen PNG (*.png)|*.png");

        if (string.IsNullOrWhiteSpace(path))
            return;

        try
        {
            File.WriteAllBytes(path, CurrentArtifact.PngBytes);
            SetSuccessStatus("Imagen QR guardada correctamente.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            SetErrorStatus($"No se pudo guardar el archivo PNG: {ex.Message}");
        }
    }

    /// <summary>
    /// Prints the active QR code as a centered 80 mm thermal sticker/label.
    /// </summary>
    [RelayCommand]
    public void PrintLabel()
    {
        ClearStatus();
        if (CurrentArtifact == null)
        {
            SetErrorStatus("Primero genera un código QR para imprimir.");
            return;
        }

        if (_printerService == null)
        {
            SetErrorStatus("El servicio de impresión no está disponible.");
            return;
        }

        try
        {
            var businessName = _settingsService?.GetSettings().BusinessName;
            if (_printerService.PrintQrLabel(CurrentArtifact, businessName))
                SetSuccessStatus("Etiqueta QR enviada a impresión 80 mm.");
        }
        catch (Exception ex)
        {
            SetErrorStatus($"No se pudo imprimir la etiqueta QR: {ex.Message}");
        }
    }

    /// <summary>
    /// Copies the encoded QR payload (or verification code) to the clipboard.
    /// </summary>
    [RelayCommand]
    public void CopyPayload()
    {
        if (CurrentArtifact == null)
            return;

        try
        {
            _dialogService.CopyTextToClipboard(CurrentArtifact.Payload);
            SetSuccessStatus("Contenido del QR copiado al portapapeles.");
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.ExternalException)
        {
            SetErrorStatus(ex.Message);
        }
    }

    /// <summary>
    /// Closes the QR modal dialog.
    /// </summary>
    [RelayCommand]
    public void Close() => RequestClose?.Invoke();

    private void ClearStatus()
    {
        StatusMessage = string.Empty;
        IsErrorMessage = false;
    }

    private void SetSuccessStatus(string message)
    {
        IsErrorMessage = false;
        StatusMessage = message;
    }

    private void SetErrorStatus(string message)
    {
        IsErrorMessage = true;
        StatusMessage = message;
    }
}
