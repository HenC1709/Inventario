using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TiendaBodegas.Application.DTOs;
using TiendaBodegas.Application.Interfaces;
using TiendaBodegas.Application.Services;
using TiendaBodegas.Domain.Enums;
using TiendaBodegas.UI.Services;

namespace TiendaBodegas.UI.ViewModels;

/// <summary>
/// ViewModel powering the QR scanner and verification modal supporting USB/Bluetooth HID scanners,
/// PNG/JPG/BMP image decoding, 6-character fallback ticket codes, and contextual actions.
/// </summary>
public partial class QrScannerViewModel : ObservableObject
{
    private readonly IQrScannerService _qrScannerService;
    private readonly IDialogService _dialogService;
    private readonly IQrImageReader? _qrImageReader;
    private readonly IDispatchService? _dispatchService;
    private readonly IAuthService? _authService;
    private readonly bool _allowLocateProduct;
    private readonly bool _allowLocateDispatch;

    [ObservableProperty]
    private string _windowTitle = "Leer y verificar código QR";

    [ObservableProperty]
    private string _windowSubtitle = "Escanea con lector USB, carga una foto del QR o escribe el código de 16 caracteres del ticket";

    [ObservableProperty]
    private string _scannedInputText = string.Empty;

    [ObservableProperty]
    private string _statusMessage = string.Empty;

    [ObservableProperty]
    private bool _isErrorMessage;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasResult))]
    [NotifyPropertyChangedFor(nameof(HasNoResult))]
    [NotifyPropertyChangedFor(nameof(IsPositiveResult))]
    [NotifyPropertyChangedFor(nameof(IsAlertResult))]
    [NotifyPropertyChangedFor(nameof(IsNeutralResult))]
    [NotifyPropertyChangedFor(nameof(ResultBadge))]
    [NotifyPropertyChangedFor(nameof(ResultTitle))]
    [NotifyPropertyChangedFor(nameof(ResultSummary))]
    [NotifyPropertyChangedFor(nameof(ResultExplanation))]
    [NotifyPropertyChangedFor(nameof(ResultRawPayload))]
    [NotifyPropertyChangedFor(nameof(CanLocateProduct))]
    [NotifyPropertyChangedFor(nameof(CanLocateDispatch))]
    [NotifyPropertyChangedFor(nameof(CanApproveDispatch))]
    [NotifyPropertyChangedFor(nameof(CanMarkDispatchSent))]
    [NotifyPropertyChangedFor(nameof(CanCopyPayload))]
    [NotifyPropertyChangedFor(nameof(CanOpenWebUrl))]
    private QrScanResolutionDto? _currentResult;

    /// <summary>Raised when the modal requests closure.</summary>
    public event Action? RequestClose;

    /// <summary>Raised when the input text box should regain keyboard focus for the next scan.</summary>
    public event Action? RequestInputFocus;

    /// <summary>
    /// Raised whenever a QR code is resolved (typed, scanned, or decoded from an image).
    /// The boolean argument is <c>true</c> when the result is an alert (tampered or not found).
    /// </summary>
    public event Action<bool>? ScanResultRevealed;

    /// <summary>Gets the key-value detail rows extracted from the last verified QR code.</summary>
    public ObservableCollection<QrScanDetailItem> DetailItems { get; } = new();

    /// <summary>Gets the plain-Spanish heading for the step-by-step usage guide.</summary>
    public string GuideHeading => "¿Cómo leer un código QR en esta ventana?";

    /// <summary>Gets the plain-Spanish numbered usage steps written clearly for all users.</summary>
    public IReadOnlyList<string> GuideSteps { get; } = new[]
    {
        "1. Con lector USB o Bluetooth: haga clic en el cuadro blanco de arriba, apunte al QR del producto o del ticket y dispare el lector. El resultado saldrá al instante.",
        "2. Desde una foto o imagen: pulse 'Leer desde imagen' y elija un archivo PNG o JPG guardado en su computador.",
        "3. Si el papel está arrugado o no tiene lector: escriba los 16 caracteres impresos debajo del QR (ejemplo: A4F2-9C1B-7E3D-08A5) y pulse 'Verificar código'."
    };

    /// <summary>Gets whether the signed-in user has administrator permissions to approve or dispatch orders.</summary>
    public bool CanManageDispatches { get; }

    /// <summary>Gets whether decoding QR codes from image files is configured.</summary>
    public bool HasImageReader => _qrImageReader != null;

    /// <summary>Gets whether a scan result is currently displayed.</summary>
    public bool HasResult => CurrentResult != null;

    /// <summary>Gets whether no scan has been executed yet.</summary>
    public bool HasNoResult => CurrentResult == null;

    /// <summary>Gets whether the current scan verified a StockFlow product, dispatch, or receipt.</summary>
    public bool IsPositiveResult => CurrentResult?.IsPositiveResult == true;

    /// <summary>Gets whether the current scan detected a tampered code or missing record.</summary>
    public bool IsAlertResult => CurrentResult?.IsAlertResult == true;

    /// <summary>Gets whether the current scan decoded a normal non-StockFlow text or URL.</summary>
    public bool IsNeutralResult => CurrentResult?.IsNeutralResult == true;

    /// <summary>Gets the short status badge label for the current verification result.</summary>
    public string ResultBadge => CurrentResult?.StatusBadge ?? string.Empty;

    /// <summary>Gets the primary headline for the current verification result.</summary>
    public string ResultTitle => CurrentResult?.Title ?? string.Empty;

    /// <summary>Gets the summary line for the current verification result.</summary>
    public string ResultSummary => CurrentResult?.Summary ?? string.Empty;

    /// <summary>Gets the plain-Spanish explanation guiding the user on what to do next.</summary>
    public string ResultExplanation => CurrentResult?.ExplanationMessage ?? string.Empty;

    /// <summary>Gets the raw decoded QR text.</summary>
    public string ResultRawPayload => CurrentResult?.RawPayload ?? string.Empty;

    /// <summary>Gets whether the user can jump directly to this product inside Inventory.</summary>
    public bool CanLocateProduct => _allowLocateProduct
        && CurrentResult is { Kind: QrScanResultKind.Product }
        && !string.IsNullOrWhiteSpace(CurrentResult.ProductSku);

    /// <summary>Gets whether the user can jump directly to this order inside Dispatches.</summary>
    public bool CanLocateDispatch => _allowLocateDispatch
        && CurrentResult is { Kind: QrScanResultKind.Dispatch, DispatchId: > 0 };

    /// <summary>Gets whether the administrator can approve the scanned pending dispatch directly.</summary>
    public bool CanApproveDispatch => CanManageDispatches
        && _dispatchService != null
        && CurrentResult is { Kind: QrScanResultKind.Dispatch, IsAuthentic: true, DispatchStatus: DispatchStatus.PendingReview, DispatchId: > 0 };

    /// <summary>Gets whether the administrator can mark the scanned approved dispatch as sent directly.</summary>
    public bool CanMarkDispatchSent => CanManageDispatches
        && _dispatchService != null
        && CurrentResult is { Kind: QrScanResultKind.Dispatch, IsAuthentic: true, DispatchStatus: DispatchStatus.Approved, DispatchId: > 0 };

    /// <summary>Gets whether the decoded payload can be copied to the clipboard.</summary>
    public bool CanCopyPayload => HasResult && !string.IsNullOrWhiteSpace(ResultRawPayload);

    /// <summary>Gets whether the decoded payload is an external HTTP/HTTPS link that can be opened.</summary>
    public bool CanOpenWebUrl => CurrentResult?.IsWebUrl == true;

    /// <summary>Gets the product SKU chosen via <see cref="LocateProductCommand"/>, if any.</summary>
    public string? LocatedProductSku { get; private set; }

    /// <summary>Gets the dispatch ID chosen via <see cref="LocateDispatchCommand"/>, if any.</summary>
    public int? LocatedDispatchId { get; private set; }

    /// <summary>Gets whether any dispatch state was modified while this scanner dialog was open.</summary>
    public bool DidModifyDispatches { get; private set; }

    /// <summary>
    /// Initializes a new instance of <see cref="QrScannerViewModel"/>.
    /// </summary>
    public QrScannerViewModel(
        IQrScannerService qrScannerService,
        IDialogService dialogService,
        IQrImageReader? qrImageReader = null,
        IDispatchService? dispatchService = null,
        IAuthService? authService = null,
        bool allowLocateProduct = false,
        bool allowLocateDispatch = false,
        string? windowTitle = null)
    {
        _qrScannerService = qrScannerService;
        _dialogService = dialogService;
        _qrImageReader = qrImageReader;
        _dispatchService = dispatchService;
        _authService = authService;
        _allowLocateProduct = allowLocateProduct;
        _allowLocateDispatch = allowLocateDispatch;

        CanManageDispatches = RolePermissions.IsAuthorized(_authService, RolePermissions.CanApproveDispatches);

        if (!string.IsNullOrWhiteSpace(windowTitle))
            WindowTitle = windowTitle.Trim();
    }

    /// <summary>
    /// Resolves and verifies the text currently inside <see cref="ScannedInputText"/>.
    /// </summary>
    [RelayCommand]
    public void ScanText()
    {
        ClearStatus();
        if (string.IsNullOrWhiteSpace(ScannedInputText))
        {
            SetErrorStatus("Escanee un código QR, cargue una imagen o escriba el código de 16 caracteres antes de verificar.");
            RequestInputFocus?.Invoke();
            return;
        }

        var resolution = _qrScannerService.ResolveScannedText(ScannedInputText);
        ApplyResolution(resolution);

        if (resolution.IsAlertResult)
            SetErrorStatus(resolution.Title);
        else
            SetSuccessStatus($"Lectura completada: {resolution.StatusBadge}.");

        ScanResultRevealed?.Invoke(resolution.IsAlertResult);
    }

    /// <summary>
    /// Prompts the user for a PNG/JPG/BMP image file, decodes its QR code, and resolves it automatically.
    /// </summary>
    [RelayCommand]
    public void ScanImageFile()
    {
        ClearStatus();
        if (_qrImageReader == null)
        {
            SetErrorStatus("La lectura de QR desde imágenes no está disponible.");
            return;
        }

        var path = _dialogService.ShowOpenFileDialog(
            "Imágenes con código QR (*.png;*.jpg;*.jpeg;*.bmp)|*.png;*.jpg;*.jpeg;*.bmp|Todos los archivos (*.*)|*.*");
        if (string.IsNullOrWhiteSpace(path))
            return;

        try
        {
            var decoded = _qrImageReader.DecodeQrFromImageFile(path);
            if (string.IsNullOrWhiteSpace(decoded))
            {
                SetErrorStatus("No se detectó ningún código QR legible en esa imagen. Intente con una foto más nítida o sin sombras.");
                return;
            }

            ScannedInputText = decoded;
            ScanText();
        }
        catch (Exception ex) when (ex is IOException or FormatException or UnauthorizedAccessException or NotSupportedException or InvalidOperationException)
        {
            SetErrorStatus($"No se pudo leer la imagen seleccionada: {ex.Message}");
        }
    }

    /// <summary>
    /// Approves the verified pending dispatch directly from the QR verification modal (administrator only).
    /// </summary>
    [RelayCommand]
    public void ApproveScannedDispatch()
    {
        if (!CanApproveDispatch || CurrentResult?.DispatchId is not int dispatchId || _dispatchService == null)
            return;

        ClearStatus();
        try
        {
            var updated = _dispatchService.ApproveDispatch(dispatchId, "Aceptado tras verificación QR");
            DidModifyDispatches = true;
            ApplyResolution(_qrScannerService.ResolveScannedText(ScannedInputText));
            SetSuccessStatus($"Envío {updated.FolioCode} aceptado correctamente. Ya puede imprimir su ticket de 80 mm.");
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            SetErrorStatus(ex.Message);
        }
    }

    /// <summary>
    /// Marks the verified approved dispatch as sent out for delivery directly from the QR modal (administrator only).
    /// </summary>
    [RelayCommand]
    public void MarkScannedDispatchSent()
    {
        if (!CanMarkDispatchSent || CurrentResult?.DispatchId is not int dispatchId || _dispatchService == null)
            return;

        ClearStatus();
        try
        {
            var updated = _dispatchService.MarkDispatched(dispatchId, "Confirmado mediante lectura QR");
            DidModifyDispatches = true;
            ApplyResolution(_qrScannerService.ResolveScannedText(ScannedInputText));
            SetSuccessStatus($"Envío {updated.FolioCode} marcado como Enviado correctamente.");
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            SetErrorStatus(ex.Message);
        }
    }

    /// <summary>
    /// Records the matched product SKU so the caller can filter Inventory to that item and closes the modal.
    /// </summary>
    [RelayCommand]
    public void LocateProduct()
    {
        if (!CanLocateProduct || string.IsNullOrWhiteSpace(CurrentResult?.ProductSku))
            return;

        LocatedProductSku = CurrentResult.ProductSku;
        RequestClose?.Invoke();
    }

    /// <summary>
    /// Records the matched dispatch ID so the caller can select that order in Dispatches and closes the modal.
    /// </summary>
    [RelayCommand]
    public void LocateDispatch()
    {
        if (!CanLocateDispatch || CurrentResult?.DispatchId is not int dispatchId)
            return;

        LocatedDispatchId = dispatchId;
        RequestClose?.Invoke();
    }

    /// <summary>Copies the raw decoded QR content to the clipboard.</summary>
    [RelayCommand]
    public void CopyPayload()
    {
        if (!CanCopyPayload)
            return;

        try
        {
            _dialogService.CopyTextToClipboard(ResultRawPayload);
            SetSuccessStatus("Contenido leído del QR copiado al portapapeles.");
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.ExternalException)
        {
            SetErrorStatus(ex.Message);
        }
    }

    /// <summary>Opens a verified HTTP/HTTPS URL decoded from a normal QR in the default browser.</summary>
    [RelayCommand]
    public void OpenWebUrl()
    {
        if (!CanOpenWebUrl || string.IsNullOrWhiteSpace(ResultRawPayload))
            return;

        try
        {
            _dialogService.OpenExternalUrl(ResultRawPayload);
            SetSuccessStatus("Enlace abierto en su navegador predeterminado.");
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            SetErrorStatus(ex.Message);
        }
    }

    /// <summary>Clears the current scan input and result to prepare for the next QR code.</summary>
    [RelayCommand]
    public void ClearScan()
    {
        ScannedInputText = string.Empty;
        CurrentResult = null;
        DetailItems.Clear();
        ClearStatus();
        RequestInputFocus?.Invoke();
    }

    /// <summary>Closes the QR scanner modal.</summary>
    [RelayCommand]
    public void Close() => RequestClose?.Invoke();

    private void ApplyResolution(QrScanResolutionDto resolution)
    {
        CurrentResult = resolution;
        DetailItems.Clear();
        foreach (var item in resolution.Details)
        {
            DetailItems.Add(item);
        }
    }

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
