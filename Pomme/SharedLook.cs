using System;
using System.Diagnostics;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;

namespace Pomme;

/// <summary>L'apparence qu'un HUD partage avec ceux des autres plugins.</summary>
internal readonly record struct Look(float Opacity, float FontSize, bool Outline, float Strength, bool Border);

/// <summary>
/// « Même apparence partout » : DailyToDo, BigBrother et Pomme se préviennent quand l'apparence de l'un change. Chaque
/// message porte sa date : le dernier réglage gagne, même si un plugin était désactivé au moment du changement.
/// Fichier identique dans les trois plugins, sauf l'espace de noms.
/// </summary>
internal sealed class SharedLook : IDisposable
{
    private const string LookGate = "Powerl3ss.Apparence";
    private const string AskGate = "Powerl3ss.Apparence.Demande";

    private readonly IDalamudPluginInterface pi;
    private readonly Configuration cfg;
    private readonly Action save;
    private readonly ICallGateProvider<long, bool, float, float, bool, float, bool, object> sender;
    private readonly ICallGateSubscriber<long, bool, float, float, bool, float, bool, object> receiver;
    private readonly ICallGateProvider<bool, object> asker;
    private readonly ICallGateSubscriber<bool, object> asked;
    private long receivedAt = -1;

    public SharedLook(IDalamudPluginInterface pi, Configuration cfg, Action save)
    {
        this.pi = pi;
        this.cfg = cfg;
        this.save = save;
        sender = pi.GetIpcProvider<long, bool, float, float, bool, float, bool, object>(LookGate);
        receiver = pi.GetIpcSubscriber<long, bool, float, float, bool, float, bool, object>(LookGate);
        asker = pi.GetIpcProvider<bool, object>(AskGate);
        asked = pi.GetIpcSubscriber<bool, object>(AskGate);
        receiver.Subscribe(Receive);
        asked.Subscribe(Answer);
        pi.UiBuilder.Draw += Tick;
        // Au chargement, chacun donne son apparence : la plus récente l'emporte.
        asker.SendMessage(true);
    }

    public void Dispose()
    {
        pi.UiBuilder.Draw -= Tick;
        receiver.Unsubscribe(Receive);
        asked.Unsubscribe(Answer);
        if (receivedAt >= 0) save();
    }

    public Look Current
    {
        get => new(cfg.HudOpacity, cfg.FontSize, cfg.TextOutline, cfg.OutlineStrength, cfg.HudBorder);
        set
        {
            (cfg.HudOpacity, cfg.FontSize, cfg.TextOutline, cfg.OutlineStrength, cfg.HudBorder) =
                (value.Opacity, value.FontSize, value.Outline, value.Strength, value.Border);
            Changed();
        }
    }

    /// <summary>Active ou coupe l'apparence commune, pour les trois plugins à la fois.</summary>
    public void Share(bool on)
    {
        cfg.SharedLook = on;
        cfg.LookStamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        Send();
    }

    private void Changed()
    {
        if (!cfg.SharedLook) return;
        cfg.LookStamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        Send();
    }

    private void Answer(bool _) => Send();

    private void Send()
    {
        if (cfg.LookStamp <= 0) return;
        sender.SendMessage(cfg.LookStamp, cfg.SharedLook, cfg.HudOpacity, cfg.FontSize, cfg.TextOutline, cfg.OutlineStrength, cfg.HudBorder);
    }

    private void Receive(long stamp, bool shared, float opacity, float fontSize, bool outline, float strength, bool border)
    {
        if (stamp <= cfg.LookStamp) return;
        cfg.LookStamp = stamp;
        cfg.SharedLook = shared;
        if (shared)
        {
            cfg.HudOpacity = opacity;
            cfg.FontSize = fontSize;
            cfg.TextOutline = outline;
            cfg.OutlineStrength = strength;
            cfg.HudBorder = border;
        }
        receivedAt = Stopwatch.GetTimestamp();
    }

    // Le fichier n'est écrit qu'une fois les messages calmés : un curseur qui glisse en envoie un par image.
    private void Tick()
    {
        if (receivedAt < 0 || Stopwatch.GetElapsedTime(receivedAt).TotalSeconds < 1d) return;
        receivedAt = -1;
        save();
    }
}
