using System;

namespace Pomme;

/// <summary>Les onglets « HUD » et « Apparence », les mêmes dans DailyToDo, BigBrother et Pomme.</summary>
internal abstract class HudSettings(string name, Plugin plugin) : SettingsPanel(name, Plugin.Pi, plugin.Save)
{
    protected static readonly Configuration D = new();
    protected Configuration Cfg => plugin.Config;

    protected override bool AffectsHud(int index) => index > 0;

    /// <summary>Les lignes du haut de l'onglet HUD ; <paramref name="command"/> est la commande du plugin.</summary>
    protected void HudWindowRows(string command)
    {
        Group("Fenêtre");
        Toggle("Afficher", $"Affiche ou masque le HUD. Aussi avec {command}, ou dans le menu « ⋯ » au survol du HUD.",
               Cfg.HudVisible, D.HudVisible, v => Cfg.HudVisible = v);
        Choice("Affichage", "Déplié, tout le contenu. Replié, une seule ligne.", new[] { "Déplié", "Replié" },
               Cfg.HudCollapsed ? 1 : 0, 0, v => Cfg.HudCollapsed = v == 1);
        Toggle("Verrouiller la position", "Le HUD ne se déplace plus et ne change plus de largeur.",
               Cfg.HudLocked, D.HudLocked, v => Cfg.HudLocked = v);
        Toggle("Laisser passer les clics", $"Une fois verrouillé, le HUD ignore la souris. Déverrouillage ici ou avec {command} lock.",
               Cfg.HudClickThrough, D.HudClickThrough, v => Cfg.HudClickThrough = v, Cfg.HudLocked);
        Command("Position", "Ramène le HUD à sa place de départ, s'il a disparu hors de l'écran.", "Replacer", () =>
        {
            plugin.ResetHudPosition();
            Say("HUD replacé.");
        });
    }

    protected void LookRows()
    {
        ThemeRows();
        var look = plugin.Look;
        Group("Tous les plugins");
        Toggle("Même apparence partout", "Un réglage changé ici change aussi dans DailyToDo, BigBrother, Pomme et BetterChat, s'ils sont installés.",
               Cfg.SharedLook, look.Share);
        Group("Fond");
        Percent("Opacité", "À 0, le fond disparaît complètement.", Cfg.HudOpacity, D.HudOpacity, 0f, 100f,
                v => look.Current = look.Current with { Opacity = v });
        Toggle("Contour du HUD", "Un fin liseré clair autour de la fenêtre.", Cfg.HudBorder, D.HudBorder,
               v => look.Current = look.Current with { Border = v });
        Group("Texte");
        Slider("Taille", "La hauteur des lignes suit la taille du texte.", Cfg.FontSize, D.FontSize, 12f, 26f, 1f, " px",
               v => look.Current = look.Current with { FontSize = v });
        Toggle("Contour sombre", "Garde le texte lisible sur le décor quand le fond est transparent.", Cfg.TextOutline, D.TextOutline,
               v => look.Current = look.Current with { Outline = v });
        Percent("Intensité du contour", "Plus la valeur est haute, plus le texte se détache du décor.", Cfg.OutlineStrength,
                D.OutlineStrength, 10f, 100f, v => look.Current = look.Current with { Strength = v }, Cfg.TextOutline);
    }
}
