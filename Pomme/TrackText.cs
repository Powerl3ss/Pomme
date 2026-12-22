using System;
using System.Linq;

namespace Pomme;

/// <summary>Mise en forme des textes du morceau, sans dépendance au jeu : testée à part.</summary>
internal static class TrackText
{
    /// <summary>La limite de Honorific pour un titre de personnage.</summary>
    internal const int MaxLength = 32;

    /// <summary>Note placée devant le titre, séparée par une espace.</summary>
    internal const string Note = "\u266A ";

    /// <summary>
    /// « ♪ Titre · Artiste » en 32 caractères au plus, note comprise. Si c'est trop long, le titre du morceau est
    /// raccourci pour laisser la place à l'artiste ; un artiste trop long pour ça laisse le titre seul.
    /// </summary>
    internal static string Title(string track, string by, bool withArtist)
    {
        const int room = MaxLength - 2; // la note et son espace
        var title = Clean(track.Length > 0 ? track : by);
        var artist = Clean(by);
        if (withArtist && artist.Length > 0 && track.Length > 0)
        {
            var full = $"{title} · {artist}";
            if (full.Length <= room) return Note + full;
            // Au moins 10 caractères du morceau, plus « … · » et l'artiste.
            var keep = room - artist.Length - 4;
            if (keep >= 10) return $"{Note}{title[..Math.Min(keep, title.Length)].TrimEnd()}… · {artist}";
        }
        return Note + (title.Length <= room ? title : title[..(room - 1)].TrimEnd() + "…");
    }

    private static string Clean(string text) => new string(text.Where(c => !char.IsControl(c)).ToArray()).Trim();

    /// <summary>Durée au format 3:07, ou 1:02:07 au-delà d'une heure.</summary>
    internal static string Clock(TimeSpan t)
    {
        if (t < TimeSpan.Zero) t = TimeSpan.Zero;
        return t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes}:{t.Seconds:00}";
    }
}
