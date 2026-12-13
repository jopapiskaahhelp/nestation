// Nestation New City CC BY-NC 3.0
using System.Text.RegularExpressions;

namespace Content.Server._Nestation.Residents;

public enum RudeKind : byte
{
    Mat,
    Insult,
    Parent,
    Filth,
    Wish,
    SloganUa,
    SloganRu,
    SloganUssr,
    Omega,
}

public static class ResidentCatalogRude
{
    private static readonly Regex MatWord = new(
        @"^(?:(?:на|по|о|за|вы|при|от|до|ни|не|рас|с)?ху[йяеи]"
        + @"|[а-я]*пизд"
        + @"|(?:за|по|на|вы|съ|отъ|объ|разъ|до|у|пере|недо|рас|при|раз)?еб[аоуилнш]"
        + @"|бля$|бля[дт]|сук[аиуе]$|суко[йю]$|сукин|сучк|сучар|сучь"
        + @"|мудак|мудил|мудозвон|гандон|гондон|залуп|говн|дерьм|жоп[аыуеой]$"
        + @"|(?:на|по|вы|об)?сра(?:ть|н|л|к)|(?:на|по|вы)?сса(?:ть|л|к)|долбоеб|долбаеб"
        + @"|отсос|дроч|елд[аыу]$|манд[аеуы]$|(?:на|по|за|вы|о)?хер(?:$|н|а$|ов))",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex SexVerb = new(
        @"^(?:за|по|на|вы|съ|отъ|объ|до|у|пере|при|раз)?(?:ебал(?:а|и)?$|ебу$|ебем$|ебнул\w*|выеб\w*|трахал\w*|поимел\w*|отымел\w*)",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex InsultWord = new(
        @"^(?:урод(?:ы|а|у|е|ом|ина|ины|ине|ищ\w*)?|дебил\w*|идиот\w*|кретин\w*|дурак\w*|дура|дуры|дуре|дурой|дурень"
        + @"|тупиц\w*|тупой|тупая|тупое|тупые|придур\w*|имбецил\w*|даун\w*|дегенерат\w*|мразь|мрази|мразот\w*"
        + @"|ничтожеств\w*|чмо|чмошн\w*|лох|лохи|лохушк\w*|лошар\w*|козел|козлы|козла|козлина|скотин\w*|скот|тварь|твари"
        + @"|свинь\w*|быдло|отброс\w*|мерзавец|мерзавк\w*|подонок|подонк\w*|негодяй|гнид\w*|падла|падаль|выродок|выродк\w*"
        + @"|сволоч\w*|паскуд\w*|ублюд\w*|шлюх\w*|шалав\w*|гад|гады|гадина|убожеств\w*|нищеброд\w*|пидор\w*|пидр\w*"
        + @"|задрот\w*|заморыш\w*|недоумок|недоумк\w*)$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex WishPattern = new(
        @"\b(?:чтоб|чтобы|пусть)\b[^.!?]{0,20}?(?:сдох|подох|сгор|сгни|умер|утон|задох|подавил|провал|заболе|сломал|разорв|сожр|съел|убил)",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly string[] WishPhrases =
    {
        "сдохни", "сдохните", "подохни", "подохните", "умри", "помри", "сгинь", "провались", "сгори", "сгорите",
        "гори в аду", "желаю тебе смерти", "желаю смерти", "желаю сдохнуть", "чтоб тебя", "чтобы тебя", "чтоб тебе пусто",
        "разорви тебя", "иди умри", "иди сдохни", "сдохнешь", "гнить тебе", "гнить в аду",
        "повесься", "вскройся", "застрелись", "удавись", "убейся",
    };

    private static readonly string[] FilthPhrases =
    {
        "рот ебал", "в рот тебе", "в рот твою", "род ебал", "рот твой ебал",
    };

    private static readonly string[] StrongParent =
    {
        "сын шлюхи", "сын суки", "сукин сын", "сучий сын", "сын собаки", "дочь шлюхи", "сукина дочь",
        "мать шлюха", "мамка шлюха", "мамаша шлюха", "мамку твою", "маму твою",
    };

    private static readonly string[] InsultPhrases =
    {
        "иди в жопу", "пошел в жопу", "в жопу тебе", "иди на хер", "пошел на хер",
    };

    private static readonly string[] Expletive = { "твою мать", "мать твою", "твою ж мать", "етить", "етит твою" };

    private static readonly HashSet<string> ParentWords = new()
    {
        "мать", "матери", "матерь", "маму", "мамку", "мамка", "мамаша", "мамашу", "мамаши", "мамы", "маме", "мамке", "мамой", "мамаше",
        "отец", "отца", "отцу", "батя", "батю", "бати", "папка", "папку", "папа", "папаша", "папашу", "родители", "родителей", "предки", "предков",
    };

    private static readonly HashSet<string> FamilyOther = new()
    {
        "родню", "родня", "родни", "род", "рода", "семью", "семья", "семьи", "семье", "сестру", "сестра", "сестры",
        "бабку", "бабушку", "деда", "дедушку", "жену", "жена", "дочь", "дочку", "сына", "брата", "мамочку", "мамочка",
    };

    private static readonly HashSet<string> Possessive = new()
    {
        "твой", "твоя", "твое", "твою", "твои", "твоей", "твоего", "твоих", "твоему", "твоим",
    };

    private static readonly HashSet<string> Directed = new()
    {
        "ты", "тебя", "тебе", "тобой", "твой", "твоя", "твое", "твою", "твои", "твоей", "твоего", "твоих",
        "вы", "вас", "вам", "иди", "идите", "пошел", "пошла",
    };

    private static readonly string[] OmegaPhrases = { "слава омеге", "слава омега", "омеге слава" };

    private static readonly string[] SloganUa =
    {
        "слава украине", "слава украини", "слава украіні", "слава україні", "героям слава", "слава нации",
        "украина понад усе", "україна понад усе", "смерть ворогам",
    };

    private static readonly string[] SloganRu = { "гойда", "слава россии", "россия вперед", "русский мир" };

    private static readonly string[] SloganUssr = { "слава ссср", "слава кпсс", "слава советскому", "за сталина", "ура товарищи", "да здравствует ссср" };

    private static bool Any(string message, string[] phrases)
    {
        foreach (var phrase in phrases)
        {
            if (message.Contains(phrase))
                return true;
        }

        return false;
    }

    public static RudeKind? Match(string message, HashSet<string> tokens)
    {
        var mat = false;
        var insult = false;
        var sex = false;
        var directed = false;
        var possessive = false;
        var family = false;
        var otherFamily = false;

        foreach (var token in tokens)
        {
            if (token.Length == 0)
                continue;

            if (MatWord.IsMatch(token))
                mat = true;
            else if (InsultWord.IsMatch(token))
                insult = true;

            if (SexVerb.IsMatch(token))
                sex = true;

            if (Directed.Contains(token))
                directed = true;

            if (Possessive.Contains(token))
                possessive = true;

            if (ParentWords.Contains(token))
                family = true;

            if (FamilyOther.Contains(token))
                otherFamily = true;
        }

        if (otherFamily && possessive)
            family = true;

        if (Any(message, OmegaPhrases))
            return RudeKind.Omega;

        var expletive = Any(message, Expletive);

        if ((family && sex) || Any(message, FilthPhrases))
            return RudeKind.Filth;

        if ((family && (mat || insult) && !expletive) || Any(message, StrongParent))
            return RudeKind.Parent;

        if (WishPattern.IsMatch(message) || Any(message, WishPhrases))
            return RudeKind.Wish;

        if (insult || (mat && directed) || Any(message, InsultPhrases))
            return RudeKind.Insult;

        if (Any(message, SloganUa))
            return RudeKind.SloganUa;

        if (Any(message, SloganRu))
            return RudeKind.SloganRu;

        if (Any(message, SloganUssr))
            return RudeKind.SloganUssr;

        return mat || expletive ? RudeKind.Mat : null;
    }
}
