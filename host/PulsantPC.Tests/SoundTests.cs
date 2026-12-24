using PulsantPC.Core;

namespace PulsantPC.Tests;

public sealed class SoundTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("pulsantpc").FullName;

    public void Dispose() => Directory.Delete(_folder, true);

    private Sound AddSound(SoundLibrary library, string page, string name)
    {
        var sound = new Sound(SoundLibrary.NewId(), name);
        Directory.CreateDirectory(Path.GetDirectoryName(library.PathOf(sound.Id))!);
        File.WriteAllText(library.PathOf(sound.Id), "audio");
        library.Add(page, sound);
        return sound;
    }

    private static string Names(SoundLibrary library, int page = 0) => string.Join(",", library.Board.Pages[page].Sounds.Select(s => s.Name));

    [Fact]
    public void La_raccolta_si_riordina_e_si_ritrova()
    {
        string second;
        using (var library = new SoundLibrary(_folder))
        {
            var first = library.Board.Pages[0].Id;
            var a = AddSound(library, first, "A");
            var b = AddSound(library, first, "B");
            var c = AddSound(library, first, "C");
            library.Move(a.Id, first, 2);
            Assert.Equal("B,C,A", Names(library));
            library.Move(a.Id, first, 0);
            Assert.Equal("A,B,C", Names(library));
            second = library.AddPage("Giochi").Id;
            library.Move(b.Id, second, int.MaxValue);
            library.Rename(c.Id, "  \n");
            library.SetVolume(a.Id, 3);
            library.SetAudio(x => x with { Volume = 0.25f, Share = true });
        }
        using var again = new SoundLibrary(_folder);
        Assert.Equal("A,C", Names(again));
        Assert.Equal("B", Names(again, 1));
        Assert.Equal(second, again.Board.Pages[1].Id);
        Assert.Equal(1, again.Board.Pages[0].Sounds[0].Volume);
        Assert.Equal((0.25f, true), (again.Board.Audio.Volume, again.Board.Audio.Share));
    }

    [Fact]
    public void Un_eliminazione_si_annulla_e_il_file_sparisce_al_riavvio()
    {
        Sound kept, gone;
        using (var library = new SoundLibrary(_folder))
        {
            var page = library.Board.Pages[0].Id;
            (kept, gone) = (AddSound(library, page, "A"), AddSound(library, page, "B"));
            var before = library.Board.Pages;
            library.Remove(gone.Id);
            library.Restore(before);
            Assert.Equal("A,B", Names(library));
            library.Remove(gone.Id);
            Assert.True(File.Exists(library.PathOf(gone.Id)));
        }
        using var again = new SoundLibrary(_folder);
        Assert.True(File.Exists(again.PathOf(kept.Id)));
        Assert.False(File.Exists(again.PathOf(gone.Id)));
    }

    [Fact]
    public void L_ultima_pagina_non_si_elimina()
    {
        using var library = new SoundLibrary(_folder);
        library.RemovePage(library.Board.Pages[0].Id);
        Assert.Single(library.Board.Pages);
    }

    [Fact]
    public void Un_elenco_rovinato_non_fa_perdere_i_file()
    {
        string path;
        using (var library = new SoundLibrary(_folder)) path = library.PathOf(AddSound(library, library.Board.Pages[0].Id, "A").Id);
        File.WriteAllText(Path.Combine(_folder, "suoni.json"), "{rotto");
        using var again = new SoundLibrary(_folder);
        Assert.Empty(again.Board.Pages[0].Sounds);
        Assert.True(File.Exists(path));
        Assert.True(File.Exists(Path.Combine(_folder, "suoni.json.rovinato")));
    }

    [Fact]
    public void Un_identificativo_inventato_viene_scartato()
    {
        File.WriteAllText(Path.Combine(_folder, "suoni.json"),
            """{"pages":[{"id":"0123456789abcdef0123456789abcdef","name":"P","sounds":[{"id":"..\\..\\x","name":"X","volume":1},null]}]}""");
        using var library = new SoundLibrary(_folder);
        Assert.Empty(library.Board.Pages[0].Sounds);
    }

    [Fact]
    public void La_voce_su_un_canale_solo_resta_a_volume_pieno()
    {
        var single = new[] { 0.5f, 0.001f, -0.4f, 0f };
        new VoiceCentering().Apply(single);
        Assert.Equal([0.5f, 0.5f, -0.4f, -0.4f], single);
        var both = new[] { 0.5f, 0.3f };
        new VoiceCentering().Apply(both);
        Assert.Equal([0.4f, 0.4f], both);
    }
}
