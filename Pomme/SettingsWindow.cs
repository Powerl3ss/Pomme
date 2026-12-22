using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace Pomme;

/// <summary>Les réglages de Pomme : la musique, le HUD et son apparence.</summary>
internal sealed class SettingsWindow(Plugin plugin) : HudSettings("Pomme", plugin)
{
    private readonly Plugin plugin = plugin;

    protected override IReadOnlyList<string> Tabs { get; } = new[] { "Musique", "HUD", "Apparence" };

    protected override void DrawTab(int index)
    {
        switch (index)
        {
            case 0: Music(); break;
            case 1: Hud(); break;
            default:
                LookRows();
                Group("Pochette");
                Slider("Taille de la pochette", "Par rapport à la taille du texte.", Cfg.CoverScale, D.CoverScale, 60f, 200f, 5f, " %",
                       v => Cfg.CoverScale = v);
                break;
        }
    }

    private void Music()
    {
        var np = plugin.Watcher.Current;
        Group("Source", np.State switch
        {
            PlayState.Unavailable => "indisponible",
            PlayState.NoPlayer => "aucun lecteur",
            PlayState.Stopped => $"{np.Source}, à l'arrêt",
            PlayState.Playing => $"en lecture dans {np.Source}",
            _ => $"en pause dans {np.Source}",
        }, np.State == PlayState.Unavailable);
        Toggle("Suivre uniquement Apple Music",
               "Désactivé, Pomme suit le lecteur que Windows met en avant : Spotify, un navigateur, le lecteur multimédia…",
               Cfg.AppleOnly, D.AppleOnly, v =>
               {
                   Cfg.AppleOnly = v;
                   plugin.Watcher.Refresh();
               });
        if (np.State == PlayState.Unavailable)
            Note("Les contrôles multimédias de Windows ne répondent pas. Pomme lit le titre là où Windows l'affiche ; sous Wine, macOS ou Linux, ils n'existent pas.", true);
        else if (np.State == PlayState.NoPlayer)
            Note(Cfg.AppleOnly
                ? "Ouvrir l'application Apple Music pour Windows (ou iTunes) et lancer un titre."
                : "Lancer un titre dans n'importe quel lecteur compatible avec les touches multimédia.");
        else if (np.HasTrack)
            Info(Plugin.Line(np), np.Album, "Le titre en cours. Commandes pour une macro : /pomme pause, /pomme suivant et /pomme precedent.");

        Group("Annonces");
        Toggle("Nouveau titre dans le chat", "Une ligne « Titre · Artiste » visible de soi seul, au début de chaque titre.",
               Cfg.AnnounceInChat, D.AnnounceInChat, v => Cfg.AnnounceInChat = v);
        Toggle("Titre dans la barre d'infos du serveur", "En haut à droite de l'écran, à côté de l'heure.", Cfg.ShowInDtr, D.ShowInDtr, v => Cfg.ShowInDtr = v);

        var on = Cfg.HonorificTitle;
        var bridge = plugin.Honorific;
        Group("Titre du personnage", !on ? "" : !bridge.Found ? "Honorific n'est pas détecté" : bridge.Current, on && !bridge.Found);
        Toggle("Musique dans le titre", "Avec le plugin Honorific : le morceau remplace le titre du personnage tant qu'il joue. Les autres le voient s'ils ont Honorific et un plugin de synchronisation en commun.",
               on, D.HonorificTitle, v => Cfg.HonorificTitle = v);
        Toggle("Ajouter l'artiste", "« ♪ Titre · Artiste » en 32 caractères au plus, la limite de Honorific : le titre est raccourci si besoin.",
               Cfg.HonorificArtist, D.HonorificArtist, v => Cfg.HonorificArtist = v, on);
        Choice("Position", "Par rapport au nom du personnage.", new[] { "Sous le nom", "Au-dessus" }, Cfg.HonorificAbove ? 1 : 0, 0,
               v => Cfg.HonorificAbove = v == 1, on);
        Toggle("Garder le titre pendant la pause", "Désactivé, le titre habituel revient dès la pause.",
               Cfg.HonorificKeepOnPause, D.HonorificKeepOnPause, v => Cfg.HonorificKeepOnPause = v, on);
        Toggle("Colorer le titre", "Désactivé, il garde la couleur normale des titres du jeu.",
               Cfg.HonorificColored, D.HonorificColored, v => Cfg.HonorificColored = v, on);
        Tint("Couleur du titre", "La couleur des lettres.", Cfg.HonorificColor, D.HonorificColor, v => Cfg.HonorificColor = v, on && Cfg.HonorificColored);

        var animation = Math.Clamp(Cfg.HonorificAnimation, 0, HonorificStyles.Animations.Length - 1);
        Choice("Halo", "L'animation de la lueur autour du titre.", HonorificStyles.Animations, animation, D.HonorificAnimation,
               v => Cfg.HonorificAnimation = v, on);
        Pick("Dégradé du halo", "Deux couleurs au choix, ou un dégradé de Honorific.", HonorificStyles.Labels,
             Math.Clamp(Cfg.HonorificGradient, -1, HonorificStyles.Sets.Length - 1) + 1, D.HonorificGradient + 1,
             v => Cfg.HonorificGradient = v - 1, on && animation > 0);
        var pair = on && animation > 0 && Cfg.HonorificGradient == -1;
        Tint("Première couleur du halo", "Le début du dégradé.", Cfg.HonorificGlowA, D.HonorificGlowA, v => Cfg.HonorificGlowA = v, pair);
        Tint("Seconde couleur du halo", "La fin du dégradé.", Cfg.HonorificGlowB, D.HonorificGlowB, v => Cfg.HonorificGlowB = v, pair);
        if (on) TitlePreview(animation);
    }

    private void Tint(string label, string help, Vector3 value, Vector3 initial, Action<Vector3> set, bool on) =>
        Color(label, help, new Vector4(value, 1f), new Vector4(initial, 1f), false, v => set(new Vector3(v.X, v.Y, v.Z)), on);

    /// <summary>Le titre tel qu'Honorific le dessine : lettres dans la couleur du titre, halo coloré autour.</summary>
    private void TitlePreview(int animation)
    {
        if (!Block(P(68f), out var min, out var width)) return;
        var max = min + new Vector2(width, P(68f));
        var np = plugin.Watcher.Current;
        var text = np.HasTrack ? HonorificBridge.Title(np, Cfg.HonorificArtist) : HonorificBridge.Note + "Titre du morceau · Artiste";
        var drawList = ImGui.GetWindowDrawList();
        drawList.AddRectFilled(min, max, Col(new Vector4(0.03f, 0.035f, 0.05f, 1f)));
        using var font = Tip.Fonts.Push(true, P(20f));
        var size = ImGui.CalcTextSize(text);
        var pad = new Vector2((width - size.X) / 2f, (max.Y - min.Y - size.Y) / 2f);

        var letters = Cfg.HonorificColored ? new Vector4(Cfg.HonorificColor, 1f) : new Vector4(0.96f, 0.96f, 0.93f, 1f);
        var glowDefault = new Vector4(0.10f, 0.10f, 0.12f, 1f);
        var ms = ImGui.GetTime() * 1000d;
        var x = min.X + pad.X;
        var y = MathF.Round(min.Y + pad.Y);
        var o = MathF.Max(1f, MathF.Round(S));
        drawList.PushClipRect(min, max, true);
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i].ToString();
            var glow = animation > 0
                ? new Vector4(HonorificStyles.Glow(Cfg.HonorificGradient, Cfg.HonorificGlowA, Cfg.HonorificGlowB, animation, i, text.Length, ms), 1f)
                : glowDefault;
            var pos = new Vector2(MathF.Round(x), y);
            var edge = Col(glow);
            for (var dx = -1; dx <= 1; dx++)
                for (var dy = -1; dy <= 1; dy++)
                    if (dx != 0 || dy != 0)
                        drawList.AddText(pos + new Vector2(dx, dy) * o, edge, c);
            drawList.AddText(pos, Col(letters), c);
            x += ImGui.CalcTextSize(c).X;
        }
        drawList.PopClipRect();
    }

    private void Hud()
    {
        HudWindowRows("/pomme");
        Group("Contenu");
        Toggle("Album", "À la suite de l'artiste.", Cfg.ShowAlbum, D.ShowAlbum, v => Cfg.ShowAlbum = v);
        Toggle("Progression", "La barre sous la pochette. Un clic dessus avance ou recule, si le lecteur l'accepte.",
               Cfg.ShowProgress, D.ShowProgress, v => Cfg.ShowProgress = v);
        Toggle("Commandes", "Titre précédent, lecture ou pause, titre suivant.", Cfg.ShowControls, D.ShowControls, v => Cfg.ShowControls = v);
        Group("Visibilité");
        Several("Masquer quand", "Plusieurs choix possibles. « Sans musique » : aucun titre en lecture ni en pause.",
                ("Sans musique", Cfg.HideWhenIdle, D.HideWhenIdle, v => Cfg.HideWhenIdle = v),
                ("En combat", Cfg.HideInCombat, D.HideInCombat, v => Cfg.HideInCombat = v),
                ("En instance", Cfg.HideInDuty, D.HideInDuty, v => Cfg.HideInDuty = v));
    }
}
