namespace WALLPAPERmanager;

public sealed record SpecialScenes(int Mask = 0, bool Solo = false, int Speed = 100, int Pause = 25,
    bool Sound = false, int Volume = 25)
{
    // Reihenfolge ist Teil der gespeicherten Platznummern und des Bitfeldes.
    internal static readonly (int Id, string Title)[] Items =
    {
        (0, "Weihnachtsmann mit Raketenrucksack"),
        (Wardrobe.Bunny, "Bunny im Champagnerglas"),
        (Wardrobe.Nurse, "Krankenschwester auf Spritze"),
        (Wardrobe.Cat, "Catwoman am Seil"),
        (Wardrobe.Stewardess, "Stewardess auf Düsenjet"),
        (Wardrobe.Waitress, "Waitress auf Rollschuhen"),
        (2, "Weihnachtsfrau auf Zuckerstange"),
        (Wardrobe.Police, "Policewoman auf Streifenwagen"),
        (Wardrobe.Cyber, "Cybergirl auf Neonboard")
    };
    internal static int LastSlot => Wardrobe.CannonSlot + Items.Length;
    internal bool Active(int slot) => (Mask & (1 << (slot - Wardrobe.CannonSlot - 1))) != 0;
    internal int Count() => System.Numerics.BitOperations.PopCount((uint)(Mask & ((1 << Items.Length) - 1)));
}

internal static class SceneCue
{
    // Kurze Mono-Effekte. Die Lautstärke wird direkt in die Samples eingerechnet.
    public static void Play(int id, int volume) => Play(id, volume, null);

    internal static void Play(int id, int volume, Func<double,double,double>? gameSample) => _ = Task.Run(() =>
    {
        try
        {
            const int rate = 22050, samples = rate * 3 / 4;
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream);
            writer.Write("RIFF"u8); writer.Write(36 + samples * 2); writer.Write("WAVEfmt "u8);
            writer.Write(16); writer.Write((short)1); writer.Write((short)1); writer.Write(rate);
            writer.Write(rate * 2); writer.Write((short)2); writer.Write((short)16);
            writer.Write("data"u8); writer.Write(samples * 2);
            double noise = 0;
            for (int i = 0; i < samples; i++)
            {
                double t = (double)i / rate;
                noise = noise * .88 + (Random.Shared.NextDouble() - .5) * .35;
                double Tone(double hz) => Math.Sin(Math.Tau * hz * t);
                double v = gameSample != null ? gameSample(t,noise) : id switch
                {
                    Wardrobe.Pirate => (2 * noise + Tone(85 - t * 70)) * Math.Exp(-6*t),
                    Wardrobe.Stewardess or 0 => (noise + .13 * Tone(300 + 350*t)) * Math.Sin(t * 4.18),
                    Wardrobe.Cat => (noise + .22 * Tone(950 - 650*t)) * Math.Sin(t * 4.18),
                    Wardrobe.Police => .26 * Math.Sin(Math.Tau * 640*t + 55*Math.Sin(13*t)) * Math.Sin(t*4.18),
                    Wardrobe.Waitress => noise * (.6 + .4 * Tone(16)),
                    Wardrobe.Nurse => .45 * Tone(640) * Math.Exp(-18 * (t % .32)),
                    Wardrobe.Bunny => .45 * Tone(850 + 1500 * (t % .15)) * Math.Exp(-25 * (t % .15)),
                    _ => .3 * (Tone(990) + Tone(id == Wardrobe.Broom ? 1485 : 1320)) * Math.Exp(-4*t)
                };
                double fade = Math.Min(1, Math.Min(t, .75-t) * 100);
                writer.Write((short)(Math.Clamp(v, -1, 1) * fade * 300 * Math.Clamp(volume, 0, 100)));
            }
            stream.Position = 0;
            using var player = new System.Media.SoundPlayer(stream);
            player.PlaySync();
        }
        catch (Exception ex) { Log.Write("Szenenton: " + ex.Message); }
    });
}
