using System.Collections.Concurrent;
using System.IO;
using System.Runtime.InteropServices;
using NAudio;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using PulsantPC.Core;

namespace PulsantPC.Windows;

public sealed record AudioDevice(string Id, string Name)
{
    /// <summary>È il testo che le caselle a discesa mostrano e che il lettore di schermo legge.</summary>
    public override string ToString() => Name;
}

public enum ShareStatus { Off, Ready, NoCable, SameAsOutput, Failed }
public enum VoiceStatus { Off, On, Failed }

/// <summary>Dispositivi audio del PC ed esito delle scelte fatte.</summary>
public sealed record SoundDevices(IReadOnlyList<AudioDevice> Outputs, IReadOnlyList<AudioDevice> Inputs, ShareStatus Share, VoiceStatus Voice)
{
    public static readonly SoundDevices Empty = new([], [], ShareStatus.Off, VoiceStatus.Off);
    public bool SameAs(SoundDevices other) =>
        Share == other.Share && Voice == other.Voice && Outputs.SequenceEqual(other.Outputs) && Inputs.SequenceEqual(other.Inputs);
}

/// <summary>
/// Fa suonare la soundboard su cuffie o casse e, se richiesto, anche sul cavo virtuale insieme alla voce.
/// Un solo thread apre e chiude i dispositivi, gli altri gli lasciano le richieste in coda.
/// </summary>
public sealed class SoundPlayer : ISoundController, IDisposable
{
    public static readonly WaveFormat Format = WaveFormat.CreateIeeeFloatWaveFormat(48000, 2);
    private static readonly TimeSpan Poll = TimeSpan.FromSeconds(1);
    /// <summary>Un'uscita aperta impedisce al PC di andare in sospensione: ferma, si chiude.</summary>
    private const long IdleMillis = 5000;

    private readonly BlockingCollection<Action> _commands = [];
    private readonly SoundLibrary _library;
    private readonly Func<bool> _isWatched;
    private readonly Action<string>? _log;
    private readonly Thread _thread;
    // Da qui in poi solo il thread dei suoni.
    private readonly List<Voice> _voices = [];
    private MMDeviceEnumerator _enumerator = null!;
    private readonly DeviceWatcher _watcher = new();
    private readonly Dictionary<DataFlow, List<AudioDevice>> _lists = [];
    private Output? _main;
    private Output? _share;
    private Microphone? _microphone;
    private SoundAudio _applied;
    private bool _noOutput;
    private long _retryAt;

    private volatile SoundNow _now;
    private volatile SoundDevices _devices = SoundDevices.Empty;

    /// <param name="isWatched">Vero se la finestra è aperta: solo allora serve tenere aggiornato l'elenco dei dispositivi.</param>
    public SoundPlayer(SoundLibrary library, Func<bool> isWatched, Action<string>? log = null)
    {
        _library = library;
        _isWatched = isWatched;
        _log = log;
        _applied = library.Board.Audio;
        _now = new SoundNow(_applied.Volume, [], false);
        library.Changed += OnLibraryChanged;
        _thread = new Thread(Run) { IsBackground = true, Name = "Suoni" };
        _thread.SetApartmentState(ApartmentState.MTA);
        _thread.Start();
    }

    public SoundBoard Board => _library.Board;
    public SoundNow Now => _now;
    public SoundDevices Devices => _devices;
    public event Action? BoardChanged;
    public event Action? NowChanged;
    public event Action? DevicesChanged;

    public void Play(string id) => Post(() => Start(id));
    public void Stop(string id) => Post(() => { foreach (var voice in _voices.Where(v => v.SoundId == id)) voice.FadeOut(); });
    public void StopAll() => Post(() => { foreach (var voice in _voices) voice.FadeOut(); });
    public void SetVolume(float volume) => _library.SetAudio(a => a with { Volume = Math.Clamp(volume, 0, 1) });

    /// <summary>Ricontrolla subito i dispositivi.</summary>
    public void Refresh() => Post(() =>
    {
        _retryAt = 0;
        CheckShare();
        PublishDevices();
    });

    private void OnLibraryChanged()
    {
        Post(ApplyLibrary);
        BoardChanged?.Invoke();
    }

    private void Post(Action action)
    {
        try { _commands.TryAdd(action); }
        catch (InvalidOperationException) { /* in chiusura */ }
    }

    private void Run()
    {
        _enumerator = new MMDeviceEnumerator();
        _enumerator.RegisterEndpointNotificationCallback(_watcher);
        Guard(() => { CheckShare(); PublishDevices(); });
        while (!_commands.IsCompleted)
        {
            // Il dispositivo può sparire in qualsiasi momento: il thread deve sopravvivere.
            if (_commands.TryTake(out var action, Poll)) Guard(action);
            else Guard(Housekeeping);
        }
        _microphone?.Dispose();
        _share?.Dispose();
        _main?.Dispose();
        foreach (var voice in _voices) voice.Dispose();
        _enumerator.UnregisterEndpointNotificationCallback(_watcher);
        _enumerator.Dispose();
    }

    private void Guard(Action action)
    {
        try { action(); }
        catch (Exception error) when (IsAudioError(error)) { _log?.Invoke($"Suoni: {error.Message}"); }
    }

    private static bool IsAudioError(Exception error) =>
        error is COMException or MmException or IOException or InvalidOperationException or UnauthorizedAccessException or ArgumentException or NotSupportedException or FormatException;

    private void Housekeeping()
    {
        if (_main is { } main && (main.Broken || main.IdleFor > IdleMillis)) Close(ref _main);
        if (_share is { Broken: true }) CloseShare();
        if (_microphone is { Broken: true }) CloseMicrophone();
        if (_applied.Share && Environment.TickCount64 >= _retryAt) CheckShare();
        if (_share is not null && _microphone is null && _share.IdleFor > IdleMillis) Close(ref _share);
        if (!_isWatched() && !_applied.Share) return;
        PublishDevices();
        CheckOutput();
        PublishNow();
    }

    private void CheckOutput() => _noOutput = _share is null && !_enumerator.HasDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);

    // ---------- Riproduzione ----------

    private void Start(string id)
    {
        if (_library.Board.Find(id) is not { } sound) return;
        // Ritoccato mentre suona, ricomincia da capo.
        foreach (var old in _voices.Where(v => v.SoundId == id)) old.FadeOut();
        if (_main is { Broken: true }) Close(ref _main);
        if (_main is null or { Voices: 0 }) OpenMain();
        if (_applied.Share && _share is null or { Broken: true }) CheckShare(open: true);

        foreach (var output in new[] { _main, _share })
        {
            if (output is null) continue;
            var voice = new Voice(id, _library.PathOf(id), output) { Gain = sound.Volume };
            _voices.Add(voice);
            output.Add(voice);
        }
        CheckOutput();
        PublishNow();
    }

    /// <summary>Apre l'uscita scelta, o quella nuova se nel frattempo Windows ha cambiato la predefinita.</summary>
    private void OpenMain()
    {
        try
        {
            using var device = Resolve(_applied.Output, DataFlow.Render);
            if (device is null) { Close(ref _main); return; }
            if (_main?.Id == device.ID) return;
            Close(ref _main);
            _main = new Output(device.ID, _enumerator, OnEnded) { Volume = _applied.Volume };
        }
        catch (Exception error) when (IsAudioError(error))
        {
            _log?.Invoke($"Uscita dei suoni non disponibile: {error.Message}");
            Close(ref _main);
        }
    }

    /// <summary>Se il dispositivo scelto è scollegato si usa quello predefinito. Null se non ce ne sono.</summary>
    private MMDevice? Resolve(string? id, DataFlow flow)
    {
        if (id is not null && List(flow).Any(d => d.Id == id)) return _enumerator.GetDevice(id);
        return _enumerator.HasDefaultAudioEndpoint(flow, Role.Multimedia) ? _enumerator.GetDefaultAudioEndpoint(flow, Role.Multimedia) : null;
    }

    private void OnEnded(Voice voice) => Post(() =>
    {
        voice.Dispose();
        if (_voices.Remove(voice)) PublishNow();
    });

    private void Close(ref Output? output)
    {
        if (output is null) return;
        var closing = output;
        output = null;
        closing.Dispose();
        foreach (var voice in _voices.Where(v => v.Output == closing).ToList())
        {
            voice.Dispose();
            _voices.Remove(voice);
        }
        PublishNow();
    }

    // ---------- Cavo virtuale e voce ----------

    private ShareStatus _shareStatus;
    private VoiceStatus _voiceStatus;

    /// <summary>Senza microfono il cavo si apre solo mentre suona qualcosa.</summary>
    private void CheckShare(bool open = false)
    {
        _retryAt = Environment.TickCount64 + 3000;
        if (!_applied.Share)
        {
            CloseShare();
            _shareStatus = ShareStatus.Off;
            return;
        }
        var outputs = List(DataFlow.Render);
        var target = outputs.FirstOrDefault(d => d.Id == _applied.ShareOutput) ??
            // VB-CABLE ha due ingressi: quello normale viene prima di «CABLE In 16ch»
            outputs.FirstOrDefault(d => d.Name.StartsWith("CABLE Input", StringComparison.OrdinalIgnoreCase)) ?? outputs.FirstOrDefault(d => IsVirtualCable(d.Name));
        string? main;
        using (var device = Resolve(_applied.Output, DataFlow.Render)) main = device?.ID;
        if (target is null || target.Id == main)
        {
            CloseShare();
            _shareStatus = target is null ? ShareStatus.NoCable : ShareStatus.SameAsOutput;
            return;
        }
        if (_share is not null && _share.Id != target.Id) CloseShare();
        if (_share is null && !open && !_applied.Microphone && _shareStatus != ShareStatus.Failed)
        {
            _shareStatus = ShareStatus.Ready;
            return;
        }
        try
        {
            _share ??= new Output(target.Id, _enumerator, OnEnded) { Volume = _applied.ShareVolume };
            _shareStatus = ShareStatus.Ready;
        }
        catch (Exception error) when (IsAudioError(error))
        {
            // Si riprova ogni pochi secondi: nel registro basta la prima volta.
            if (_shareStatus != ShareStatus.Failed) _log?.Invoke($"Cavo virtuale non disponibile: {error.Message}");
            _shareStatus = ShareStatus.Failed;
            return;
        }
        CheckMicrophone();
    }

    private void CheckMicrophone()
    {
        var before = _voiceStatus;
        if (!_applied.Microphone)
        {
            CloseMicrophone();
            return;
        }
        try
        {
            // Il capo d'uscita del cavo non è un microfono: collegarlo farebbe tornare indietro i suoni.
            var inputs = List(DataFlow.Capture).Where(d => !IsVirtualCable(d.Name)).ToList();
            string? preferred;
            using (var device = Resolve(_applied.MicrophoneInput, DataFlow.Capture)) preferred = device?.ID;
            var input = inputs.FirstOrDefault(d => d.Id == preferred) ?? inputs.FirstOrDefault();
            if (input is null)
            {
                CloseMicrophone();
                _voiceStatus = VoiceStatus.Failed;
                return;
            }
            if (_microphone?.Id == input.Id) return;
            CloseMicrophone();
            _microphone = new Microphone(input.Id, _enumerator);
            _share!.Add(_microphone);
            _voiceStatus = VoiceStatus.On;
        }
        catch (Exception error) when (IsAudioError(error))
        {
            if (before != VoiceStatus.Failed) _log?.Invoke($"Microfono non disponibile: {error.Message}");
            CloseMicrophone();
            _voiceStatus = VoiceStatus.Failed;
        }
    }

    private void CloseMicrophone()
    {
        if (_microphone is not null)
        {
            _share?.Remove(_microphone);
            _microphone.Dispose();
            _microphone = null;
        }
        _voiceStatus = VoiceStatus.Off;
    }

    private void CloseShare()
    {
        CloseMicrophone();
        Close(ref _share);
    }

    /// <summary>VB-CABLE e VoiceMeeter: uscite che altri programmi vedono come microfono.</summary>
    public static bool IsVirtualCable(string name) =>
        name.Contains("VB-Audio", StringComparison.OrdinalIgnoreCase) || name.Contains("CABLE ", StringComparison.Ordinal) || name.Contains("VoiceMeeter", StringComparison.OrdinalIgnoreCase);

    // ---------- Stato ----------

    private void ApplyLibrary()
    {
        var board = _library.Board;
        var before = _applied;
        _applied = board.Audio;
        foreach (var voice in _voices)
        {
            if (board.Find(voice.SoundId) is { } sound) voice.Gain = sound.Volume;
            else voice.FadeOut();
        }
        if (_main is not null) _main.Volume = _applied.Volume;
        if (_share is not null) _share.Volume = _applied.ShareVolume;
        if (before.Output != _applied.Output) Close(ref _main);
        if ((before with { Volume = 0, ShareVolume = 0 }) != (_applied with { Volume = 0, ShareVolume = 0 }))
        {
            CheckShare();
            PublishDevices();
        }
        if (before.Volume != _applied.Volume) PublishNow();
    }

    private void PublishNow()
    {
        var latest = new SoundNow(_applied.Volume, [.. _voices.Where(v => !v.Fading).Select(v => v.SoundId).Distinct()], _noOutput);
        if (latest.Volume == _now.Volume && latest.NoOutput == _now.NoOutput && latest.Playing.SequenceEqual(_now.Playing)) return;
        _now = latest;
        NowChanged?.Invoke();
    }

    private void PublishDevices()
    {
        var latest = new SoundDevices(List(DataFlow.Render), List(DataFlow.Capture), _shareStatus, _voiceStatus);
        if (latest.SameAs(_devices)) return;
        _devices = latest;
        DevicesChanged?.Invoke();
    }

    /// <summary>Leggere i nomi è lento e farebbe aspettare i suoni: si rifà solo se qualcosa è cambiato.</summary>
    private List<AudioDevice> List(DataFlow flow)
    {
        if (_watcher.TakeChange()) _lists.Clear();
        if (_lists.TryGetValue(flow, out var known)) return known;
        var found = new List<AudioDevice>();
        foreach (var device in _enumerator.EnumerateAudioEndPoints(flow, DeviceState.Active))
            using (device) found.Add(new AudioDevice(device.ID, device.FriendlyName));
        return _lists[flow] = found;
    }

    /// <summary>Windows avvisa quando un dispositivo si collega, si scollega o cambia nome.</summary>
    private sealed class DeviceWatcher : IMMNotificationClient
    {
        private int _changed;
        public bool TakeChange() => Interlocked.Exchange(ref _changed, 0) == 1;
        private void Mark() => Volatile.Write(ref _changed, 1);

        public void OnDeviceStateChanged(string deviceId, DeviceState newState) => Mark();
        public void OnDeviceAdded(string pwstrDeviceId) => Mark();
        public void OnDeviceRemoved(string deviceId) => Mark();
        public void OnDefaultDeviceChanged(DataFlow flow, Role role, string defaultDeviceId) => Mark();
        public void OnPropertyValueChanged(string pwstrDeviceId, PropertyKey key) => Mark();
    }

    public void Dispose()
    {
        _library.Changed -= OnLibraryChanged;
        _commands.CompleteAdding();
        _thread.Join(TimeSpan.FromSeconds(3));
    }

    /// <summary>Un'uscita aperta con il suo mescolatore.</summary>
    private sealed class Output : ISampleProvider, IDisposable
    {
        private readonly MMDevice _device;
        private readonly WasapiOut _player;
        private readonly MixingSampleProvider _mixer = new(Format) { ReadFully = true };
        private int _voices;
        private long _lastUse = Environment.TickCount64;

        public Output(string id, MMDeviceEnumerator devices, Action<Voice> ended)
        {
            Id = id;
            _device = devices.GetDevice(id);
            _player = new WasapiOut(_device, AudioClientShareMode.Shared, true, 30);
            _player.PlaybackStopped += (_, _) => Broken = true;
            _mixer.MixerInputEnded += (_, e) =>
            {
                if (e.SampleProvider is not Voice voice) return;
                Interlocked.Decrement(ref _voices);
                _lastUse = Environment.TickCount64;
                ended(voice);
            };
            try
            {
                _player.Init(this.ToWaveProvider());
                _player.Play();
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        public string Id { get; }
        /// <summary>Il dispositivo è stato scollegato.</summary>
        public volatile bool Broken;
        public volatile float Volume = 1;
        public int Voices => Volatile.Read(ref _voices);
        public long IdleFor => Voices > 0 ? 0 : Environment.TickCount64 - Volatile.Read(ref _lastUse);
        public WaveFormat WaveFormat => Format;

        public void Add(ISampleProvider source)
        {
            if (source is Voice) Interlocked.Increment(ref _voices);
            _mixer.AddMixerInput(source);
        }

        public void Remove(ISampleProvider source) => _mixer.RemoveMixerInput(source);

        public int Read(float[] buffer, int offset, int count)
        {
            var read = _mixer.Read(buffer, offset, count);
            // Più suoni insieme possono superare il massimo.
            for (var i = offset; i < offset + read; i++) buffer[i] = Math.Clamp(buffer[i], -1f, 1f);
            return read;
        }

        public void Dispose()
        {
            _player.Dispose();
            _device.Dispose();
        }
    }

    /// <summary>Un suono in corso su un'uscita.</summary>
    private sealed class Voice : ISampleProvider, IDisposable
    {
        private const int FadeSamples = 960 * 2; // 20 ms, per non sentire uno schiocco
        private readonly WaveFileReader _reader;
        private readonly ISampleProvider _samples;
        private float _gain = -1;
        private volatile bool _fading;

        public Voice(string soundId, string path, Output output)
        {
            SoundId = soundId;
            Output = output;
            _reader = new WaveFileReader(path);
            _samples = _reader.ToSampleProvider();
        }

        public string SoundId { get; }
        public Output Output { get; }
        public volatile float Gain = 1;
        public bool Fading => _fading;
        public WaveFormat WaveFormat => Format;

        public void FadeOut() => _fading = true;

        public int Read(float[] buffer, int offset, int count)
        {
            var fading = _fading;
            var read = _samples.Read(buffer, offset, fading ? Math.Min(count, FadeSamples) : count);
            // Il volume dei suoni e quello dell'uscita cambiano gradualmente dentro il blocco.
            var target = fading ? 0 : Gain * Output.Volume;
            if (_gain < 0) _gain = target;
            var step = read == 0 ? 0 : (target - _gain) / read;
            for (var i = 0; i < read; i++) buffer[offset + i] *= _gain += step;
            _gain = target;
            // Restituendo meno di quanto chiesto il mescolatore lo considera finito.
            return fading && read == count ? read - 2 : read;
        }

        public void Dispose() => _reader.Dispose();
    }

    /// <summary>La voce, pronta da mescolare ai suoni.</summary>
    private sealed class Microphone : ISampleProvider, IDisposable
    {
        private static readonly TimeSpan MaxDelay = TimeSpan.FromMilliseconds(120);
        private readonly MMDevice _device;
        private readonly WasapiCapture _capture;
        private readonly BufferedWaveProvider _buffer = new(Format) { BufferDuration = TimeSpan.FromMilliseconds(500), DiscardOnBufferOverflow = true };
        private readonly ISampleProvider _samples;
        private readonly VoiceCentering _centering = new();

        public Microphone(string id, MMDeviceEnumerator devices)
        {
            Id = id;
            _samples = _buffer.ToSampleProvider();
            _device = devices.GetDevice(id);
            _capture = new WasapiCapture(_device, true, 20) { WaveFormat = Format };
            _capture.DataAvailable += (_, e) =>
            {
                // I due orologi non vanno mai pari: se la voce resta indietro si recupera.
                if (_buffer.BufferedDuration > MaxDelay) _buffer.ClearBuffer();
                _centering.Apply(MemoryMarshal.Cast<byte, float>(e.Buffer.AsSpan(0, e.BytesRecorded)));
                _buffer.AddSamples(e.Buffer, 0, e.BytesRecorded);
            };
            _capture.RecordingStopped += (_, _) => Broken = true;
            try
            {
                _capture.StartRecording();
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        public string Id { get; }
        public volatile bool Broken;
        public WaveFormat WaveFormat => Format;
        public int Read(float[] buffer, int offset, int count) => _samples.Read(buffer, offset, count);

        public void Dispose()
        {
            _capture.Dispose();
            _device.Dispose();
        }
    }
}
