using System;
using System.Numerics;
using Pomme;

var checks = 0;
void Check(bool ok, string name)
{
    if (!ok) throw new Exception(name);
    checks++;
}
void Same<T>(T expected, T actual, string name) => Check(Equals(expected, actual), $"{name} : « {actual} » au lieu de « {expected} »");

// Titre du personnage : jamais plus de 32 caractères, la limite de Honorific.
Same("♪ Morceau · Artiste", TrackText.Title("Morceau", "Artiste", true), "Court");
Same("♪ Morceau", TrackText.Title("Morceau", "Artiste", false), "Sans l'artiste");
Same("♪ Artiste", TrackText.Title("", "Artiste", true), "Titre inconnu");
Same("♪ Morceau", TrackText.Title(" Mor\nceau ", "", true), "Caractères de contrôle");
Same("♪ Un morceau au titre… · Artiste", TrackText.Title("Un morceau au titre vraiment long", "Artiste", true), "Titre raccourci");
var random = new Random(7);
for (var i = 0; i < 2000; i++)
{
    var text = TrackText.Title(new string('a', random.Next(0, 60)), new string('b', random.Next(1, 60)), i % 2 == 0);
    Check(text.Length is > 2 and <= TrackText.MaxLength, $"Longueur de « {text} »");
}

// Durées.
Same("0:00", TrackText.Clock(TimeSpan.FromSeconds(-3)), "Durée négative");
Same("3:07", TrackText.Clock(new TimeSpan(0, 3, 7)), "Minutes");
Same("1:02:07", TrackText.Clock(new TimeSpan(1, 2, 7)), "Heures");

// Halo de l'aperçu : fixe, il ne dépend pas du temps ; en pulsation, tout le titre a la même couleur.
var (red, blue) = (new Vector3(1f, 0f, 0f), new Vector3(0f, 0f, 1f));
Same(HonorificStyles.Glow(-1, red, blue, 3, 4, 10, 0d), HonorificStyles.Glow(-1, red, blue, 3, 4, 10, 9999d), "Halo fixe");
Same(HonorificStyles.Glow(0, red, blue, 2, 0, 10, 500d), HonorificStyles.Glow(0, red, blue, 2, 9, 10, 500d), "Pulsation");
Same(red, HonorificStyles.Glow(-1, red, blue, 3, 0, 10, 0d), "Première couleur");
Same(HonorificStyles.Sets.Length + 1, HonorificStyles.Labels.Length, "Libellés");

Console.WriteLine($"{checks} vérifications réussies.");
