using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PulsantPC.App.Services;
using PulsantPC.Core;
using QRCoder;

namespace PulsantPC.App.ViewModels;

public enum PairingStep { Closed, Scan, Confirm, Waiting, Done, NoNetwork }

/// <summary>Finestra "Collega un telefono": QR, conferma del codice ed esito.</summary>
public sealed partial class PairingViewModel : ObservableObject
{
    private readonly HostRuntime _host;
    private readonly DispatcherTimer _timer;
    private PairingRequest? _request;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOpen), nameof(IsScan), nameof(IsConfirm), nameof(IsWaiting), nameof(IsDone), nameof(IsNoNetwork))]
    private PairingStep _step;
    [ObservableProperty] private ImageSource? _qr;
    [ObservableProperty] private string _remaining = "";
    [ObservableProperty] private string _code = "";
    [ObservableProperty] private string _deviceName = "";

    public bool IsOpen => Step != PairingStep.Closed;
    public bool IsScan => Step == PairingStep.Scan;
    public bool IsConfirm => Step == PairingStep.Confirm;
    public bool IsWaiting => Step == PairingStep.Waiting;
    public bool IsDone => Step == PairingStep.Done;
    public bool IsNoNetwork => Step == PairingStep.NoNetwork;

    public PairingViewModel(HostRuntime host, Dispatcher dispatcher)
    {
        _host = host;
        _timer = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Normal, (_, _) => Tick(), dispatcher) { IsEnabled = false };
        host.Pairing.TokenChanged += () => dispatcher.BeginInvoke(DrawQr);
        host.Pairing.Requested += request => dispatcher.BeginInvoke(() =>
        {
            _request = request;
            DeviceName = request.DeviceName;
            Code = request.Code.Insert(3, " ");
            Step = PairingStep.Confirm;
        });
        host.Pairing.RequestEnded += request => dispatcher.BeginInvoke(() =>
        {
            if (_request != request) return;
            _request = null;
            // Rifiutato o annullato dal telefono: si torna al QR.
            if (Step == PairingStep.Confirm) Step = PairingStep.Scan;
        });
        host.Pairing.Paired += device => dispatcher.BeginInvoke(() =>
        {
            DeviceName = device.Name;
            Step = PairingStep.Done;
            _timer.Stop();
            host.Pairing.Close();
        });
    }

    [RelayCommand]
    private void Open()
    {
        if (IsOpen && !IsNoNetwork) return;
        _host.Pairing.Open();
        Step = _host.PairingUri() is null ? PairingStep.NoNetwork : PairingStep.Scan;
        _timer.Start();
        Tick();
    }

    [RelayCommand]
    private void Close()
    {
        Step = PairingStep.Closed;
        _timer.Stop();
        _host.Pairing.Close();
    }

    [RelayCommand]
    private void Accept()
    {
        Step = PairingStep.Waiting;
        _request?.Accept();
    }

    [RelayCommand]
    private void Reject()
    {
        Step = PairingStep.Scan;
        _request?.Reject();
    }

    private void Tick()
    {
        if (_host.Pairing.Current is not { } current) return;
        var left = current.Expires - DateTimeOffset.UtcNow;
        if (left <= TimeSpan.Zero)
        {
            if (Step == PairingStep.Waiting) Step = PairingStep.Scan; // il telefono non ha risposto
            _host.Pairing.Open();
            return;
        }
        Remaining = $"Il codice cambia tra {(int)left.TotalMinutes}:{left.Seconds:00}";
    }

    private void DrawQr()
    {
        if (_host.PairingUri() is not { } uri)
        {
            Qr = null;
            if (IsScan) Step = PairingStep.NoNetwork;
            return;
        }
        using var data = QRCodeGenerator.GenerateQrCode(uri, QRCodeGenerator.ECCLevel.M);
        var png = new PngByteQRCode(data).GetGraphic(8);
        var image = BitmapFrame.Create(new MemoryStream(png), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        image.Freeze();
        Qr = image;
    }
}
