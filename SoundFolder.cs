using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

namespace DodgeMod;

/// <summary>
/// The dodge's own sounds: built into DodgeMod.dll, or every WAV file in a folder of the same name next to it (which
/// replaces the built-in ones), loaded the first time they're needed; each play picks one of them at random (never the
/// same one twice in a row). Without any, the game's footstep is used.
/// <list type="bullet">
/// <item>Sidestep: the side step, and the dive roll's push-off.</item>
/// <item>RollLand: when the roll hits the floor.</item>
/// </list>
/// </summary>
internal sealed class SoundFolder
{
    public static readonly SoundFolder Sidestep = new("Sidestep", "Side step sounds");
    public static readonly SoundFolder RollLand = new("RollLand", "Roll landing sounds");

    public readonly string Folder;
    private readonly string _what;
    private readonly List<AudioClip> _clips = new();
    private bool _loaded;
    private int _last = -1;

    private SoundFolder(string folder, string what)
    {
        Folder = folder;
        _what = what;
    }

    public bool HasClips
    {
        get
        {
            if (!_loaded) Load();
            _clips.RemoveAll(c => !Util.Alive(c));
            return _clips.Count > 0;
        }
    }

    public AudioClip Pick()
    {
        if (!HasClips) return null;
        int i = UnityEngine.Random.Range(0, _clips.Count);
        if (_clips.Count > 1 && i == _last) i = (i + 1) % _clips.Count;
        _last = i;
        return _clips[i];
    }

    /// <summary>
    /// The player's own WAV files from the folder next to DodgeMod.dll if there are any that play; otherwise the
    /// built-in ones (embedded in the DLL as "Folder/name.wav").
    /// </summary>
    private void Load()
    {
        _loaded = true;
        var names = new List<string>();

        string dir = null;
        try { dir = Path.GetDirectoryName(typeof(Plugin).Assembly.Location); } catch { }
        if (string.IsNullOrEmpty(dir)) dir = Path.Combine(BepInEx.Paths.PluginPath, "DodgeMod");
        dir = Path.Combine(dir, Folder);
        if (Directory.Exists(dir))
        {
            foreach (var file in Directory.GetFiles(dir, "*.wav"))
            {
                string name = Path.GetFileName(file);
                try { Add(name, File.ReadAllBytes(file), names); }
                catch (Exception e) { Plugin.L.LogWarning($"{_what}: {name}: {e.Message}"); }
            }
            if (_clips.Count > 0)
            {
                Plugin.L.LogInfo($"{_what}: {_clips.Count} of your own from the {Folder} folder ({string.Join(", ", names)}), one at random each time.");
                return;
            }
            Plugin.L.LogInfo($"{_what}: no playable WAV files in the {Folder} folder, so the built-in ones are used.");
        }

        var asm = typeof(Plugin).Assembly;
        string prefix = Folder + "/";
        foreach (var res in asm.GetManifestResourceNames())
        {
            if (!res.StartsWith(prefix, StringComparison.Ordinal) || !res.EndsWith(".wav", StringComparison.OrdinalIgnoreCase)) continue;
            string name = res.Substring(prefix.Length);
            try
            {
                using var s = asm.GetManifestResourceStream(res);
                using var m = new MemoryStream();
                s.CopyTo(m);
                Add(name, m.ToArray(), names);
            }
            catch (Exception e) { Plugin.L.LogWarning($"{_what}: built-in {name}: {e.Message}"); }
        }
        Plugin.L.LogInfo(_clips.Count > 0
            ? $"{_what}: {_clips.Count} built in ({string.Join(", ", names)}), one at random each time."
            : $"{_what}: none available, so her footsteps are used.");
    }

    private void Add(string name, byte[] bytes, List<string> names)
    {
        if (!Wav.Read(bytes, out var data, out int channels, out int rate, out string error))
        {
            Plugin.L.LogWarning($"{_what}: {name} can't be played: {error}");
            return;
        }
        int frames = data.Length / channels;
        string bare = Path.GetFileNameWithoutExtension(name);
        var clip = AudioClip.Create($"DodgeMod.{Folder}.{bare}", frames, channels, rate, false);
        if (!Util.Alive(clip) || !clip.SetData(data, 0))
        {
            Plugin.L.LogWarning($"{_what}: the game wouldn't take {name}.");
            return;
        }
        clip.hideFlags = HideFlags.HideAndDontSave; // kept across scene loads and the game's asset clean-ups
        _clips.Add(clip);
        names.Add($"{bare} {frames / (float)rate:0.00}s");
    }
}

/// <summary>Reads a WAV file (8/16/24/32-bit PCM or float) into samples for AudioClip.SetData.</summary>
internal static class Wav
{
    public static bool Read(byte[] b, out float[] samples, out int channels, out int rate, out string error)
    {
        samples = null;
        channels = rate = 0;
        if (b.Length < 12 || Tag(b, 0) != "RIFF" || Tag(b, 8) != "WAVE")
        {
            error = "it isn't a WAV file";
            return false;
        }

        int format = -1, bits = 0, block = 0, data = -1, size = 0;
        for (int pos = 12; pos + 8 <= b.Length;)
        {
            string id = Tag(b, pos);
            long len = BitConverter.ToUInt32(b, pos + 4);
            int body = pos + 8;
            if (body + len > b.Length) len = b.Length - body; // cut short: use what's there
            if (id == "fmt " && len >= 16)
            {
                format = BitConverter.ToUInt16(b, body);
                channels = BitConverter.ToUInt16(b, body + 2);
                rate = BitConverter.ToInt32(b, body + 4);
                block = BitConverter.ToUInt16(b, body + 12);
                bits = BitConverter.ToUInt16(b, body + 14);
                if (format == 0xFFFE && len >= 26) format = BitConverter.ToUInt16(b, body + 24); // extensible: its sub-format
            }
            else if (id == "data")
            {
                data = body;
                size = (int)len;
            }
            pos = (int)(body + len + (len & 1));
        }

        if (format < 0 || data < 0)
        {
            error = format < 0 ? "it has no format part" : "it has no sound data";
            return false;
        }
        if (channels < 1 || channels > 8 || rate < 4000 || rate > 192000)
        {
            error = $"{channels} channels at {rate} Hz isn't supported";
            return false;
        }
        bool pcm = format == 1 && (bits == 8 || bits == 16 || bits == 24 || bits == 32);
        bool flt = format == 3 && (bits == 32 || bits == 64);
        if (!pcm && !flt)
        {
            error = $"its sample format ({format}, {bits}-bit) isn't supported; save it as 16-bit PCM";
            return false;
        }
        int bytes = bits / 8;
        if (block < bytes * channels) block = bytes * channels;
        int frames = size / block;
        if (frames < 1)
        {
            error = "it's empty";
            return false;
        }

        samples = new float[frames * channels];
        int k = 0;
        for (int f = 0; f < frames; f++)
        {
            int p = data + f * block;
            for (int c = 0; c < channels; c++, p += bytes)
            {
                samples[k++] = flt
                    ? bits == 32 ? BitConverter.ToSingle(b, p) : (float)BitConverter.ToDouble(b, p)
                    : bits switch
                    {
                        8 => (b[p] - 128) / 128f,
                        16 => BitConverter.ToInt16(b, p) / 32768f,
                        24 => (b[p] | b[p + 1] << 8 | (sbyte)b[p + 2] << 16) / 8388608f,
                        _ => BitConverter.ToInt32(b, p) / 2147483648f,
                    };
            }
        }
        error = null;
        return true;
    }

    private static string Tag(byte[] b, int at) => Encoding.ASCII.GetString(b, at, 4);
}
