// Nestation New City CC BY-NC 3.0
using Robust.Shared.Random;

namespace Content.Server._Nestation.Residents;

public static class ResidentBioGenerator
{
    private static readonly string[] Origins =
    {
        "с Марса",
        "с орбитальной станции у газового гиганта",
        "с шахтерской колонии на астероидах",
        "из портового города на Луне",
        "из маленькой колонии на окраине сектора",
        "с перенаселенной планеты-города",
        "из семьи торговцев-кочевников",
        "с аграрной планеты",
        "из тихого поселка у озера на Земле",
        "с дальней заставы",
    };

    private static readonly string[] Pasts =
    {
        "<был|была> грузчиком в порту",
        "<чинил|чинила> обшивку шаттлов",
        "<мыл|мыла> палубы на грузовых судах",
        "<торговал|торговала> мелочью на рынках",
        "<учился|училась> на механика, но <бросил|бросила>",
        "<работал|работала> на заводе по сборке скафандров",
        "<был|была> стажером в корпоративной канцелярии",
        "<ходил|ходила> в рейсы на рудовозах",
        "<служил|служила> в охране складов",
        "<перебивался|перебивалась> случайными заработками",
    };

    private static readonly string[] Hobbies =
    {
        "собирать необычные винтики",
        "играть в карты на сигареты",
        "мастерить безделушки из хлама",
        "насвистывать старые мелодии",
        "читать потрепанные книги",
        "рыбачить в космосе, хотя это глупо",
        "коллекционировать монетки",
        "готовить странные супы",
        "рисовать на стенах углем",
        "травить байки в баре",
        "разглядывать звезды из иллюминатора",
        "чинить чужие часы",
        "выращивать цветы в консервных банках",
        "писать письма, которые некому отправить",
    };

    private static readonly string[] Fears =
    {
        "темноты и тишины",
        "космоса за бортом",
        "голода",
        "высоты",
        "одиночества",
        "тесных помещений",
        "огня",
        "забвения",
        "вида крови",
        "громких звуков",
        "больших толп",
        "болезней",
    };

    private static readonly string[] Dreams =
    {
        "накопить на собственный домик на планете",
        "увидеть настоящее море",
        "найти потерянного друга",
        "открыть свой бар",
        "научиться читать звезды",
        "вернуться домой",
        "дожить до тихой старости",
        "стать уважаемым человеком",
        "улететь подальше от всех станций",
        "заработать на добротные сапоги",
    };

    private static readonly string[] Habits =
    {
        "всегда проверяет карманы дважды",
        "разговаривает сам с собой",
        "никогда не садится спиной к двери",
        "по утрам пьет горячую воду",
        "щелкает суставами пальцев",
        "считает шаги",
        "грызет ногти",
        "прячет заначку в ботинке",
        "насвистывает, когда нервничает",
        "здоровается с каждым прохожим",
        "поправляет одежду по сто раз",
        "крестится перед едой",
    };

    private static readonly (ResidentTrait A, ResidentTrait B)[] Pairs =
    {
        (ResidentTrait.Brave, ResidentTrait.Coward),
        (ResidentTrait.Aggressive, ResidentTrait.Peaceful),
        (ResidentTrait.Friendly, ResidentTrait.Grumpy),
        (ResidentTrait.Talkative, ResidentTrait.Quiet),
        (ResidentTrait.Lazy, ResidentTrait.Hardworking),
    };

    private static readonly ResidentTrait[] Singles =
    {
        ResidentTrait.Greedy,
        ResidentTrait.Paranoid,
        ResidentTrait.Curious,
        ResidentTrait.Joker,
        ResidentTrait.Pious,
    };

    public static void Fill(IRobustRandom rng, ResidentComponent comp, string fullName, string speciesName, int age, bool female)
    {
        var bio = comp.Bio;
        bio.FullName = fullName;
        var parts = fullName.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        bio.FirstName = parts.Length > 0 ? parts[0] : fullName;
        bio.LastName = parts.Length > 1 ? string.Join(' ', parts, 1, parts.Length - 1) : string.Empty;
        bio.SpeciesName = speciesName;
        bio.Age = age;
        bio.Female = female;

        bio.Origin = rng.Pick(Origins);
        bio.Past = ResidentText.Gender(rng.Pick(Pasts), female);
        bio.Hobby = rng.Pick(Hobbies);
        bio.Fear = rng.Pick(Fears);
        bio.Dream = rng.Pick(Dreams);
        bio.Habit = rng.Pick(Habits);

        var traits = ResidentTrait.None;
        foreach (var (a, b) in Pairs)
        {
            if (!rng.Prob(0.55f))
                continue;

            traits |= rng.Prob(0.5f) ? a : b;
        }

        foreach (var single in Singles)
        {
            if (rng.Prob(0.18f))
                traits |= single;
        }

        if (rng.Prob(0.25f))
            traits |= ResidentTrait.Smoker;

        if (rng.Prob(0.3f))
            traits |= ResidentTrait.Drinker;

        if ((traits & ~(ResidentTrait.Smoker | ResidentTrait.Drinker)) == ResidentTrait.None)
            traits |= rng.Prob(0.5f) ? ResidentTrait.Friendly : ResidentTrait.Quiet;

        comp.Traits = traits;
        comp.Courage = Math.Clamp(0.5f + (traits.HasFlag(ResidentTrait.Brave) ? 0.3f : 0f) - (traits.HasFlag(ResidentTrait.Coward) ? 0.3f : 0f) + rng.NextFloat(-0.1f, 0.1f), 0.05f, 0.98f);
        comp.Aggression = Math.Clamp(0.3f + (traits.HasFlag(ResidentTrait.Aggressive) ? 0.35f : 0f) - (traits.HasFlag(ResidentTrait.Peaceful) ? 0.2f : 0f) + (traits.HasFlag(ResidentTrait.Grumpy) ? 0.1f : 0f) + rng.NextFloat(-0.1f, 0.1f), 0.02f, 0.98f);
        comp.Sociability = Math.Clamp(0.5f + (traits.HasFlag(ResidentTrait.Friendly) ? 0.2f : 0f) + (traits.HasFlag(ResidentTrait.Talkative) ? 0.25f : 0f) - (traits.HasFlag(ResidentTrait.Quiet) ? 0.25f : 0f) - (traits.HasFlag(ResidentTrait.Grumpy) ? 0.1f : 0f) + rng.NextFloat(-0.1f, 0.1f), 0.05f, 0.98f);
        comp.Curiosity = Math.Clamp(0.4f + (traits.HasFlag(ResidentTrait.Curious) ? 0.35f : 0f) + rng.NextFloat(-0.1f, 0.1f), 0.05f, 0.98f);
        comp.Diligence = Math.Clamp(0.5f + (traits.HasFlag(ResidentTrait.Hardworking) ? 0.3f : 0f) - (traits.HasFlag(ResidentTrait.Lazy) ? 0.3f : 0f) + rng.NextFloat(-0.1f, 0.1f), 0.05f, 0.98f);

        comp.Inquisitive = traits.HasFlag(ResidentTrait.Curious) || rng.Prob(0.4f);

        var born = female ? "Родилась" : "Родился";
        bio.Short = $"{born} {bio.Origin}. Раньше {bio.Past}. Любит {bio.Hobby}.";
        bio.Backstory = $"{bio.FullName}, {age} лет, {speciesName}. {born} {bio.Origin}. Раньше {bio.Past}. Любит {bio.Hobby}. Боится {bio.Fear}. Мечтает {bio.Dream}. Привычка: {bio.Habit}.";
    }
}
