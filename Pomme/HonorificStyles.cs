using System;
using System.Globalization;
using System.Numerics;

namespace Pomme;

/// <summary>
/// Les dégradés animés de Honorific, pour l'aperçu des réglages. Honorific anime le halo du titre, pas les lettres.
/// Chaque dégradé est résumé ici par 12 couleurs relevées à intervalles réguliers dans celui de Honorific : l'aperçu
/// est fidèle à l'œil, le rendu en jeu reste celui de Honorific.
/// </summary>
internal static class HonorificStyles
{
    /// <summary>Choix « Animation du halo », dans l'ordre des réglages.</summary>
    internal static readonly string[] Animations = { "Aucune", "Vague", "Pulsation", "Fixe" };

    /// <summary>Valeur attendue par Honorific (Pulse = 0, Wave = 1, Static = 2) pour un choix des réglages.</summary>
    internal static int? AnimationCode(int choice) => choice switch
    {
        1 => 1,
        2 => 0,
        3 => 2,
        _ => null,
    };

    /// <summary>Les dégradés de Honorific, dans son ordre : l'indice est celui qu'il attend.</summary>
    internal static readonly (string Name, int Steps, string Stops)[] Sets =
    {
        ("Arc-en-ciel des fiertés", 64, "E40303 FC7B00 FFE500 35961E 005DB7 5233A6 732982 3E39BC 006691 61AA18 FFD400 F76301"),
        ("Transgenre", 64, "5BCEFA BDB7D0 F9CBD4 FFFCFD F8C6D0 B3B9D4 65CCF6 C7B4CC FAD1D9 FEF7F8 F8C0CB A9BBD8"),
        ("Lesbien", 64, "D52D00 EDEE5D FFA466 FDF8FB D162A4 B24A89 A50A66 B65791 DA80B5 FFF1E7 FDA357 E8C64A"),
        ("Bisexuel", 40, "D60270 BF207F A14792 9B4F96 814B99 323FA2 0A39A7 4642A0 954E97 9B4F96 A93D8D C7167A"),
        ("Noir et blanc", 64, "FFFFFF D7D7D7 A6A6A6 7D7D7D 555555 242424 040404 2D2D2D 5D5D5D 868686 AEAEAE DFDFDF"),
        ("Noir et rouge", 64, "FF0000 CC0000 900000 5D0000 2B0000 000000 000000 000000 350000 670000 9A0000 D70000"),
        ("Noir et bleu", 64, "0000FF 0000CC 000090 00005D 00002B 000000 000000 000000 000035 000067 00009A 0000D7"),
        ("Noir et jaune", 64, "FFFF00 CCCC00 909000 5D5D00 2B2B00 000000 000000 000000 353500 676700 9A9A00 D7D700"),
        ("Noir et vert", 64, "00FF00 00CC00 009000 005D00 002B00 000000 000000 000000 003500 006700 009A00 00D700"),
        ("Noir et rose", 64, "FF00FF CC00CC 900090 5D005D 2B002B 000000 000000 000000 350035 670067 9A009A D700D7"),
        ("Noir et cyan", 64, "00FFFF 00CCCC 009090 005D5D 002B2B 000000 000000 000000 003535 006767 009A9A 00D7D7"),
        ("Fleur de cerisier", 64, "EECEFF E3B2D6 DE91BC F07BE0 FD67F7 E262BE CE5D8E D4738F E896A6 F9B4B8 FAC3D0 F2CBF2"),
        ("Doré", 64, "FF9200 FF9D13 FFAA2B FFB63E FFC151 FFCE69 FFEBAE FFE679 FFD25C FFC144 FFB02C FF9C0E"),
        ("Arc-en-ciel pastel", 64, "FFBCBC FFDABC FEFEBC E1FFBC C3FFBC BCFFDA BCFFF8 BCE5FF BCBFFF DABCFF FABCFF FFBCDE"),
        ("Arc-en-ciel sombre", 64, "320000 321700 313200 1A3200 033200 003219 003230 001C32 010132 190032 310032 320016"),
        ("Non-binaire", 64, "FFF433 FFFAA4 E9DAF5 B17EDA 673B8B 000000 000000 110A17 7945A2 BC90E0 F4EDFA FFF98E"),
    };

    /// <summary>Libellés du choix « Dégradé » : « Deux couleurs » (indice -1 pour Honorific), puis les dégradés.</summary>
    internal static readonly string[] Labels = BuildLabels();

    private static string[] BuildLabels()
    {
        var labels = new string[Sets.Length + 1];
        labels[0] = "Deux couleurs";
        for (var i = 0; i < Sets.Length; i++) labels[i + 1] = Sets[i].Name;
        return labels;
    }

    private static readonly Vector3[][] Decoded = Decode();

    private static Vector3[][] Decode()
    {
        var all = new Vector3[Sets.Length][];
        for (var i = 0; i < Sets.Length; i++)
        {
            var parts = Sets[i].Stops.Split(' ');
            all[i] = new Vector3[parts.Length];
            for (var j = 0; j < parts.Length; j++)
            {
                var v = int.Parse(parts[j], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                all[i][j] = new Vector3((v >> 16 & 0xFF) / 255f, (v >> 8 & 0xFF) / 255f, (v & 0xFF) / 255f);
            }
        }
        return all;
    }

    /// <summary>
    /// Couleur du halo d'un caractère, calculée comme Honorific : le dégradé avance d'un cran toutes les 75 ms ;
    /// en vague, chaque caractère est décalé d'un cran ; en pulsation, tout le titre a la même couleur ;
    /// fixe, le dégradé entier s'étale une fois sur le titre.
    /// </summary>
    internal static Vector3 Glow(int set, Vector3 first, Vector3 second, int animation, int index, int length, double milliseconds)
    {
        var steps = set >= 0 && set < Sets.Length ? Sets[set].Steps : 64;
        var tick = animation is 1 or 2 ? (long)(milliseconds / 75d) : 0L;
        var shift = animation switch
        {
            2 => 0,
            3 => (long)MathF.Round(index / (float)Math.Max(1, length) * steps),
            _ => index,
        };
        var position = ((tick + shift) % steps + steps) % steps / (float)steps;
        return set >= 0 && set < Sets.Length ? Sample(Decoded[set], position) : TwoColours(first, second, position);
    }

    private static Vector3 Sample(Vector3[] stops, float t)
    {
        var x = t * stops.Length;
        var i = (int)MathF.Floor(x) % stops.Length;
        var j = (i + 1) % stops.Length;
        return Vector3.Lerp(stops[i], stops[j], x - MathF.Floor(x));
    }

    /// <summary>Le dégradé à deux couleurs de Honorific : la première, passage à la seconde, puis retour.</summary>
    private static Vector3 TwoColours(Vector3 first, Vector3 second, float t)
    {
        var u = t * 65535f;
        const float a = 10000f, b = 23000f, c = 65535f - 23000f, d = 65535f - 10000f;
        if (u <= a || u >= d) return first;
        if (u < b) return Vector3.Lerp(first, second, (u - a) / (b - a));
        if (u <= c) return second;
        return Vector3.Lerp(second, first, (u - c) / (d - c));
    }
}
