using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using PulsantPC.Core;

namespace PulsantPC.Windows;

/// <summary>
/// Volume generale e dei programmi. Tutte le chiamate audio passano da un solo thread,
/// che esegue i comandi e controlla periodicamente cosa è cambiato in Windows.
/// </summary>
public sealed class VolumeController : IVolumeController, IDisposable
{
    private const string SystemSoundsId = "system";
    private static readonly TimeSpan ActivePoll = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan IdlePoll = TimeSpan.FromSeconds(2);

    private readonly BlockingCollection<Action<Snapshot>> _commands = [];
    private readonly ConcurrentDictionary<string, byte[]?> _icons = new();
    private readonly Dictionary<uint, Program?> _processes = [];
    private readonly AudioMemory _memory;
    private readonly Func<bool> _isWatched;
    private readonly Action<string>? _log;
    private readonly Thread _thread;
    private volatile VolumeState _state = VolumeState.Empty;

    /// <param name="isWatched">Vero se qualcuno sta guardando i volumi: in caso contrario si controlla più di rado.</param>
    /// <param name="memoryPath">File con gli ultimi volumi dei programmi.</param>
    public VolumeController(Func<bool> isWatched, string memoryPath, Action<string>? log = null)
    {
        _memory = new AudioMemory(memoryPath, log);
        _isWatched = isWatched;
        _log = log;
        _thread = new Thread(Run) { IsBackground = true, Name = "Volume" };
        _thread.SetApartmentState(ApartmentState.MTA);
        _thread.Start();
    }

    public VolumeState State => _state;
    public event Action<VolumeState>? StateChanged;

    public byte[]? GetIcon(string id) => _icons.GetValueOrDefault(id);

    public void SetVolume(string id, float volume) => Post(snapshot =>
    {
        volume = Math.Clamp(volume, 0, 1);
        if (id == VolumeState.MasterId)
        {
            if (snapshot.Device is { } device) device.AudioEndpointVolume.MasterVolumeLevelScalar = volume;
        }
        else
        {
            foreach (var session in snapshot.Sessions(id)) session.SimpleAudioVolume.Volume = volume;
            if (snapshot.Silent.FirstOrDefault(p => p.Id == id) is { } program) _memory.Plan(program.File!, volume, null);
        }
    });

    public void SetMuted(string id, bool muted) => Post(snapshot =>
    {
        if (id == VolumeState.MasterId)
        {
            if (snapshot.Device is { } device) device.AudioEndpointVolume.Mute = muted;
        }
        else
        {
            foreach (var session in snapshot.Sessions(id)) session.SimpleAudioVolume.Mute = muted;
            if (snapshot.Silent.FirstOrDefault(p => p.Id == id) is { } program) _memory.Plan(program.File!, null, muted);
        }
    });

    /// <summary>Aggiorna subito, senza attendere il prossimo controllo.</summary>
    public void Refresh() => Post(_ => { });

    public void Dispose()
    {
        _commands.CompleteAdding();
        _thread.Join(TimeSpan.FromSeconds(2));
    }

    private void Post(Action<Snapshot> command)
    {
        try { _commands.Add(command); }
        catch (InvalidOperationException) { /* in chiusura */ }
    }

    private void Run()
    {
        using var enumerator = new MMDeviceEnumerator();
        while (!_commands.IsCompleted)
        {
            _commands.TryTake(out var command, _isWatched() || _memory.HasPlans ? ActivePoll : IdlePoll);
            try
            {
                using var snapshot = Capture(enumerator);
                // Trascinando un cursore arrivano molti comandi: si eseguono insieme.
                for (; command is not null; _commands.TryTake(out command)) Execute(command, snapshot);
                Publish(Read(snapshot));
                _memory.SaveSometimes();
            }
            catch (Exception error) when (error is COMException or InvalidCastException or FileNotFoundException)
            {
                // Succede quando un'uscita audio viene scollegata proprio ora: si riprova al giro dopo.
                _log?.Invoke($"Audio non disponibile: {error.Message}");
            }
        }
        _memory.Save();
    }

    private void Execute(Action<Snapshot> command, Snapshot snapshot)
    {
        try { command(snapshot); }
        catch (COMException error) { _log?.Invoke($"Volume non impostato: {error.Message}"); }
    }

    private void Publish(VolumeState state)
    {
        if (state.SameAs(_state)) return;
        _state = state;
        StateChanged?.Invoke(state);
    }

    private Snapshot Capture(MMDeviceEnumerator enumerator)
    {
        if (!enumerator.HasDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia)) return new Snapshot(null, [], []);
        var device = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
        var manager = device.AudioSessionManager;
        var sessions = new List<(Program Program, AudioSessionControl Session)>();
        var alive = new HashSet<uint>();
        for (var i = 0; i < manager.Sessions.Count; i++)
        {
            var session = manager.Sessions[i];
            if (session.State != AudioSessionState.AudioSessionStateExpired)
            {
                var pid = session.GetProcessID;
                alive.Add(pid);
                // I suoni di PulsantPC hanno già il loro volume.
                if (pid != Environment.ProcessId && Identify(session, pid) is { } program)
                {
                    sessions.Add((program, session));
                    if (program.File is { } file && _memory.TakePlan(file) is { } plan)
                        (session.SimpleAudioVolume.Volume, session.SimpleAudioVolume.Mute) = (plan.Volume, plan.Muted);
                    continue;
                }
            }
            session.Dispose();
        }
        // Un programma apre l'audio solo quando suona. Se in passato lo ha fatto, lo si mostra appena c'è la finestra.
        var silent = new List<Program>();
        foreach (var pid in OpenWindows.Processes())
        {
            alive.Add(pid);
            if (Identify(null, pid) is { File: { } file } program && _memory.HasPlayed(file) &&
                silent.All(p => p.Id != program.Id) && sessions.All(s => s.Program.Id != program.Id)) silent.Add(program);
        }
        foreach (var gone in _processes.Keys.Where(pid => !alive.Contains(pid)).ToList()) _processes.Remove(gone);
        return new Snapshot(device, sessions, silent);
    }

    private VolumeState Read(Snapshot snapshot)
    {
        if (snapshot.Device is not { } device) return VolumeState.Empty;
        var master = new VolumeItem(VolumeState.MasterId, "Volume generale",
            Round(device.AudioEndpointVolume.MasterVolumeLevelScalar), device.AudioEndpointVolume.Mute);
        var apps = snapshot.All
            .GroupBy(s => s.Program.Id)
            .Select(group =>
            {
                var program = group.First().Program;
                var item = new VolumeItem(program.Id, program.Name,
                    Round(group.Max(s => s.Session.SimpleAudioVolume.Volume)),
                    group.All(s => s.Session.SimpleAudioVolume.Mute));
                if (program.File is { } file) _memory.Seen(file, item.Volume, item.Muted);
                return item;
            })
            .Concat(snapshot.Silent.Select(p => _memory.Last(p.File!) is var last ? new VolumeItem(p.Id, p.Name, last.Volume, last.Muted) : null!))
            .OrderBy(a => a.Id == SystemSoundsId)
            .ThenBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        return new VolumeState(master, apps);
    }

    private static float Round(float value) => MathF.Round(value, 3);

    private Program? Identify(AudioSessionControl? session, uint pid)
    {
        if (session?.IsSystemSoundsSession == true) return new Program(SystemSoundsId, "Suoni di sistema", null);
        if (_processes.TryGetValue(pid, out var known)) return known;

        Program? found = null;
        if (ProcessInfo.PathOf(pid) is { } path)
        {
            // Il telefono riceve un identificativo opaco, mai il percorso del programma.
            var id = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(path.ToLowerInvariant())).AsSpan(0, 8));
            _icons.GetOrAdd(id, _ => ProcessInfo.IconOf(path));
            found = new Program(id, ProcessInfo.NameOf(path), ProcessInfo.IsPartOfWindows(path) ? null : Path.GetFileName(path).ToLowerInvariant());
        }
        else if (ProcessInfo.PlainNameOf(pid) is { } name)
        {
            found = new Program("p" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(name)).AsSpan(0, 8)), name, null);
        }
        _processes[pid] = found;
        return found;
    }

    /// <param name="File">Nome dell'eseguibile; assente per ciò che fa parte di Windows.</param>
    private sealed record Program(string Id, string Name, string? File);

    /// <param name="silent">Programmi aperti che non hanno ancora avviato l'audio.</param>
    private sealed class Snapshot(MMDevice? device, List<(Program Program, AudioSessionControl Session)> sessions, List<Program> silent) : IDisposable
    {
        public MMDevice? Device => device;
        public IReadOnlyList<(Program Program, AudioSessionControl Session)> All => sessions;
        public IReadOnlyList<Program> Silent => silent;
        public IEnumerable<AudioSessionControl> Sessions(string id) => sessions.Where(s => s.Program.Id == id).Select(s => s.Session);

        public void Dispose()
        {
            foreach (var (_, session) in sessions) session.Dispose();
            device?.Dispose();
        }
    }
}
