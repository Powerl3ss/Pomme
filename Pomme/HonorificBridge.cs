using System;
using System.Linq;
using System.Text.Json;
using Dalamud.Plugin.Ipc;

namespace Pomme;

/// <summary>
/// Le titre écouté en guise de titre du personnage, par l'interface que Honorific ouvre aux autres plugins.
/// Honorific limite les titres à 32 caractères et retire ceux des joueurs qu'il ne voit plus (changement de zone,
/// déconnexion) : le titre est donc renvoyé après chaque changement de zone et de temps en temps par sécurité.
/// </summary>
internal sealed class HonorificBridge : IDisposable
{
    internal const int MaxLength = 32;
    private const int LocalPlayer = 0; // le personnage du joueur est le premier objet de la table

    private readonly Plugin plugin;
    private readonly ICallGateSubscriber<int, string, object> set;
    private readonly ICallGateSubscriber<int, object> clear;
    private readonly ICallGateSubscriber<(uint, uint)> version;
    private readonly ICallGateSubscriber<object> ready;

    private string sent = "";    // dernier titre accepté par Honorific, au format qu'il attend
    private long holdUntil;      // pas d'envoi avant ce moment (zone en chargement, Honorific absent)
    private long refreshAt;      // renvoi de sécurité du même titre
    private long nextCheck;

    internal HonorificBridge(Plugin plugin)
    {
        this.plugin = plugin;
        var pi = Plugin.Pi;
        set = pi.GetIpcSubscriber<int, string, object>("Honorific.SetCharacterTitle");
        clear = pi.GetIpcSubscriber<int, object>("Honorific.ClearCharacterTitle");
        version = pi.GetIpcSubscriber<(uint, uint)>("Honorific.ApiVersion");
        ready = pi.GetIpcSubscriber<object>("Honorific.Ready");
        ready.Subscribe(Resend);
        Plugin.ClientState.TerritoryChanged += OnTerritoryChanged;
    }

    /// <summary>Honorific répond (installé et activé). Vérifié toutes les 10 secondes.</summary>
    internal bool Found { get; private set; }

    /// <summary>Le titre envoyé en ce moment, vide si aucun.</summary>
    internal string Current { get; private set; } = "";

    private void OnTerritoryChanged(uint _) => Resend();

    private void Resend()
    {
        sent = "";
        // Laisse au personnage le temps d'apparaître dans la nouvelle zone.
        holdUntil = Environment.TickCount64 + 3000;
    }

    internal void Update(NowPlaying np)
    {
        var cfg = plugin.Config;
        var now = Environment.TickCount64;
        if (now >= nextCheck)
        {
            nextCheck = now + 10_000;
            try
            {
                Found = version.InvokeFunc().Item1 >= 3;
            }
            catch
            {
                Found = false;
            }
        }

        if (!Plugin.ClientState.IsLoggedIn)
        {
            // Honorific oublie les titres à la déconnexion.
            sent = "";
            Current = "";
            return;
        }

        var show = cfg.HonorificTitle && np.HasTrack && (np.State == PlayState.Playing || cfg.HonorificKeepOnPause);
        var text = show ? Title(np, cfg.HonorificArtist) : "";
        if (text.Length == 0)
        {
            if (Current.Length > 0) Clear();
            return;
        }

        var json = Json(text, cfg);
        if (json == sent ? now < refreshAt : now < holdUntil) return;

        try
        {
            set.InvokeAction(LocalPlayer, json);
            sent = json;
            Current = text;
            refreshAt = now + 30_000;
        }
        catch
        {
            // Honorific absent ou pas encore prêt : nouvel essai dans 10 secondes.
            sent = "";
            Current = "";
            holdUntil = now + 10_000;
        }
    }

    /// <summary>Le titre au format de Honorific, avec le halo animé s'il est choisi.</summary>
    private static string Json(string text, Configuration cfg)
    {
        var animation = HonorificStyles.AnimationCode(cfg.HonorificAnimation);
        var set = Math.Clamp(cfg.HonorificGradient, -1, HonorificStyles.Sets.Length - 1);
        var twoColours = animation != null && set == -1;
        return JsonSerializer.Serialize(new
        {
            Title = text,
            IsPrefix = cfg.HonorificAbove,
            Color = cfg.HonorificColored ? Vec(cfg.HonorificColor) : null,
            Glow = twoColours ? Vec(cfg.HonorificGlowA) : null,
            Color3 = twoColours ? Vec(cfg.HonorificGlowB) : null,
            GradientColourSet = animation != null ? set : (int?)null,
            GradientAnimationStyle = animation,
        });
    }

    private static object Vec(System.Numerics.Vector3 v) => new { v.X, v.Y, v.Z };

    private void Clear()
    {
        try { clear.InvokeAction(LocalPlayer); }
        catch { /* Honorific absent : rien à retirer */ }
        sent = "";
        Current = "";
    }

    /// <summary>Note placée devant le titre, séparée par une espace.</summary>
    internal const string Note = "\u266A ";

    /// <summary>
    /// « ♪ Titre · Artiste » en 32 caractères au plus, note comprise. Si c'est trop long, le titre du morceau est
    /// raccourci pour laisser la place à l'artiste ; un artiste trop long pour ça laisse le titre seul.
    /// </summary>
    internal static string Title(NowPlaying np, bool withArtist)
    {
        const int room = MaxLength - 2; // la note et son espace
        var title = Clean(np.Title.Length > 0 ? np.Title : np.Artist);
        var artist = Clean(np.Artist);
        if (withArtist && artist.Length > 0 && np.Title.Length > 0)
        {
            var full = $"{title} · {artist}";
            if (full.Length <= room) return Note + full;
            // Au moins 10 caractères du morceau, plus « … · » et l'artiste.
            var keep = room - artist.Length - 4;
            if (keep >= 10) return $"{Note}{title[..keep].TrimEnd()}… · {artist}";
        }
        return Note + (title.Length <= room ? title : title[..(room - 1)].TrimEnd() + "…");
    }

    private static string Clean(string text) => new string(text.Where(c => !char.IsControl(c)).ToArray()).Trim();

    public void Dispose()
    {
        Plugin.ClientState.TerritoryChanged -= OnTerritoryChanged;
        ready.Unsubscribe(Resend);
        if (Current.Length > 0) Clear();
    }
}
