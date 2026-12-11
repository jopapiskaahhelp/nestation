// Nestation New City CC BY-NC 3.0
namespace Content.Server._Nestation.Residents;

public static class ResidentCatalog
{
    public static readonly (string Key, string Category)[] ItemKeywords =
    {
        ("handcuffs", "cuffs"),
        ("cablecuffs", "cuffs"),
        ("ziptie", "cuffs"),
        ("cuffs", "cuffs"),
        ("cigpack", "cigpack"),
        ("cigarettepack", "cigpack"),
        ("cigcase", "cigpack"),
        ("cigarette", "cigarette"),
        ("cigar", "cigarette"),
        ("lighter", "lighter"),
        ("matchbox", "lighter"),
        ("matchstick", "lighter"),
        ("pillcanister", "medkit"),
        ("pill", "pill"),
        ("medkit", "medkit"),
        ("firstaid", "medkit"),
        ("gauze", "gauze"),
        ("bandage", "gauze"),
        ("brutepack", "brutepack"),
        ("bruisepack", "brutepack"),
        ("ointment", "ointment"),
        ("burnmesh", "ointment"),
        ("regenerativemesh", "ointment"),
        ("flashlight", "flashlight"),
        ("lantern", "flashlight"),
        ("seclite", "flashlight"),
        ("toolbox", "toolbox"),
        ("crowbar", "crowbar"),
        ("wrench", "wrench"),
        ("screwdriver", "screwdriver"),
        ("welder", "welder"),
        ("multitool", "multitool"),
        ("gloves", "gloves"),
        ("beret", "hat"),
        ("helmet", "hat"),
        ("hat", "hat"),
        ("cap", "hat"),
        ("mask", "mask"),
        ("shoes", "shoes"),
        ("boots", "shoes"),
        ("sneakers", "shoes"),
        ("spacesuit", "suit"),
        ("hardsuit", "suit"),
        ("armor", "suit"),
        ("backpack", "bag"),
        ("duffel", "bag"),
        ("satchel", "bag"),
        ("idcard", "idcard"),
        ("pda", "pda"),
        ("cash", "cash"),
        ("credit", "cash"),
        ("book", "book"),
        ("paper", "paper"),
        ("pen", "paper"),
        ("crayon", "paper"),
        ("plush", "toy"),
        ("toy", "toy"),
        ("figure", "toy"),
        ("balloon", "toy"),
        ("bikehorn", "clown"),
        ("banana", "clown"),
        ("bucket", "janitor"),
        ("mop", "janitor"),
        ("soap", "janitor"),
        ("trashbag", "janitor"),
        ("extinguisher", "extinguisher"),
        ("oxygentank", "tank"),
        ("emergencytank", "tank"),
        ("grenade", "grenade"),
        ("explosive", "grenade"),
        ("pistol", "gun"),
        ("revolver", "gun"),
        ("rifle", "gun"),
        ("shotgun", "gun"),
        ("smg", "gun"),
        ("taser", "gun"),
        ("disabler", "gun"),
        ("laser", "gun"),
        ("knife", "melee"),
        ("dagger", "melee"),
        ("sword", "melee"),
        ("katana", "melee"),
        ("machete", "melee"),
        ("baton", "melee"),
        ("spear", "melee"),
        ("pickaxe", "melee"),
        ("fireaxe", "melee"),
        ("battery", "battery"),
        ("powercell", "battery"),
        ("bat", "melee"),
        ("cablecoil", "cable"),
        ("beaker", "container"),
        ("vial", "container"),
        ("cards", "cards"),
        ("dice", "cards"),
        ("guitar", "instrument"),
        ("violin", "instrument"),
        ("saxophone", "instrument"),
        ("trumpet", "instrument"),
        ("harmonica", "instrument"),
        ("accordion", "instrument"),
        ("camera", "camera"),
        ("headset", "radio"),
        ("radio", "radio"),
    };

    public static readonly string[] AlcoholKeywords =
    {
        "beer", "drinkale", "whiskey", "whisky", "vodka", "wine", "drinkrum", "drinkgin", "tequila", "cognac", "absinthe",
        "champagne", "vermouth", "liquor", "kahlua", "sake", "mead", "brandy", "moonshine", "cocktail", "bourbon",
        "patron", "goldschlager", "cremewhite", "hooch",
    };

    public static readonly HashSet<string> CuriousTakeables = new()
    {
        "flashlight", "crowbar", "wrench", "screwdriver", "gloves", "hat", "cash", "book", "paper", "toy",
        "clown", "camera", "radio", "cards", "instrument", "battery", "janitor", "extinguisher",
    };

    public static readonly HashSet<string> HealingCategories = new()
    {
        "pill", "gauze", "brutepack", "ointment",
    };

    public static readonly (string Key, string Id)[] HostileKeywords =
    {
        ("xeno", "hostile-xeno"),
        ("spider", "hostile-spider"),
        ("carp", "hostile-carp"),
        ("dragon", "hostile-dragon"),
        ("zombie", "hostile-zombie"),
        ("blob", "hostile-blob"),
        ("bear", "hostile-bear"),
        ("cobra", "hostile-cobra"),
        ("snake", "hostile-snake"),
        ("slime", "hostile-slime"),
        ("revenant", "hostile-revenant"),
        ("mimic", "hostile-mimic"),
        ("ratking", "hostile-ratking"),
        ("syndicate", "hostile-syndicate"),
        ("nukeop", "hostile-syndicate"),
    };

    public static readonly (string Key, string Id)[] AnimalKeywords =
    {
        ("mobcat", "animal-cat"),
        ("mobdog", "animal-dog"),
        ("mobcorgi", "animal-corgi"),
        ("mobmouse", "animal-mouse"),
        ("mobmonkey", "animal-monkey"),
        ("mobchicken", "animal-chicken"),
        ("mobcow", "animal-cow"),
        ("mobgoat", "animal-goat"),
        ("mobpig", "animal-pig"),
        ("mobfox", "animal-fox"),
        ("moblizard", "animal-lizard"),
        ("mobbat", "animal-bat"),
        ("mobparrot", "animal-parrot"),
        ("mobduck", "animal-duck"),
        ("mobcrab", "animal-crab"),
        ("mobfrog", "animal-frog"),
    };

    public static readonly Dictionary<string, string> Species = new()
    {
        { "Human", "species-human" },
        { "Reptilian", "species-reptilian" },
        { "Vox", "species-vox" },
        { "Moth", "species-moth" },
        { "Diona", "species-diona" },
        { "SlimePerson", "species-slimeperson" },
        { "Dwarf", "species-dwarf" },
        { "Vulpkanin", "species-vulpkanin" },
        { "Tajaran", "species-tajaran" },
        { "Arachnid", "species-arachnid" },
        { "Skeleton", "species-skeleton" },
        { "IPC", "species-ipc" },
    };

    public static readonly Dictionary<string, string> Jobs = new()
    {
        { "Captain", "job-captain" },
        { "HeadOfPersonnel", "job-hop" },
        { "HeadOfSecurity", "job-hos" },
        { "Warden", "job-warden" },
        { "SecurityOfficer", "job-officer" },
        { "SecurityCadet", "job-officer" },
        { "Detective", "job-detective" },
        { "ChiefMedicalOfficer", "job-cmo" },
        { "MedicalDoctor", "job-doctor" },
        { "MedicalIntern", "job-doctor" },
        { "Chemist", "job-chemist" },
        { "Paramedic", "job-paramedic" },
        { "Psychologist", "job-psychologist" },
        { "ResearchDirector", "job-rd" },
        { "Scientist", "job-scientist" },
        { "ResearchAssistant", "job-scientist" },
        { "ChiefEngineer", "job-ce" },
        { "StationEngineer", "job-engineer" },
        { "TechnicalAssistant", "job-engineer" },
        { "AtmosphericTechnician", "job-atmos" },
        { "Quartermaster", "job-qm" },
        { "CargoTechnician", "job-cargo" },
        { "SalvageSpecialist", "job-salvage" },
        { "Janitor", "job-janitor" },
        { "Bartender", "job-bartender" },
        { "Chef", "job-chef" },
        { "Botanist", "job-botanist" },
        { "Clown", "job-clown" },
        { "Mime", "job-mime" },
        { "Musician", "job-musician" },
        { "Librarian", "job-librarian" },
        { "Chaplain", "job-chaplain" },
        { "Lawyer", "job-lawyer" },
        { "Passenger", "job-passenger" },
        { "ServiceWorker", "job-passenger" },
        { "Reporter", "job-reporter" },
    };

    public static readonly (string[] Words, string Id)[] Intents =
    {
        (new[] { "убью", "прикончу", "сдохни", "зарежу", "пристрелю", "урою", "порву", "сдохнешь" }, "hear-threat"),
        (new[] { "дурак", "идиот", "тупой", "урод", "мразь", "сволочь", "придурок", "дебил", "тупица", "лох" }, "hear-insult"),
        (new[] { "где зомби", "откуда зомби", "сколько зомби", "где они", "где мертвецы", "где мертвяки" }, "hear-where-zombie"),
        (new[] { "зомби", "мертвец", "мертвяк", "ходячие", "заражен", "вирус", "укусил", "укус" }, "hear-zombie"),
        (new[] { "где оружие", "чем драться", "где взять оружие", "чем отбиться" }, "hear-where-weapon"),
        (new[] { "баррикад", "заприте", "закройте дверь", "заблокируйте", "закрыться", "запереться" }, "hear-barricade"),
        (new[] { "прячьтесь", "спрячься", "в шкаф", "укройтесь", "прятаться", "прячемся" }, "hear-hide"),
        (new[] { "прикрой", "помоги отбиться", "бей его", "бейте их", "в бой", "дерись" }, "hear-fight-help"),
        (new[] { "оружие", "дубина", "бита", "чем бить", "ломом" }, "hear-weapon"),
        (new[] { "аптечк", "бинты", "лекарств", "таблетк", "мазь", "перевяз" }, "hear-medkit"),
        (new[] { "не бойся", "успокойся", "держись", "все будет хорошо", "не паникуй", "спокойно" }, "hear-cheer"),
        (new[] { "подожди", "погоди", "стой тут", "жди" }, "hear-wait"),
        (new[] { "что нашел", "что в шкаф", "есть что полезное", "что взял", "нашел что", "лут" }, "hear-loot"),
        (new[] { "зажигалк", "огонька", "спичк" }, "hear-lighter"),
        (new[] { "сколько времени", "который час" }, "hear-time"),
        (new[] { "что за станция", "где мы", "куда мы попали" }, "hear-station"),
        (new[] { "капитан", "начальник", "кто главный", "командир" }, "hear-boss"),
        (new[] { "грустно", "весело", "ты чего", "что с тобой", "все нормально" }, "hear-mood"),
        (new[] { "спать", "отдохни", "поспи", "устал" }, "hear-sleep"),
        (new[] { "секрет", "тайна", "признайся" }, "hear-secret"),
        (new[] { "врач", "доктор", "медик", "хилл", "лечи", "ранен", "умираю" }, "hear-medic"),
        (new[] { "охрана", "сб ", "полиция", "стража", "арестуйте", "вор" }, "hear-security"),
        (new[] { "пожар", "горим", "горит", "огонь" }, "hear-fire"),
        (new[] { "на помощь", "помоги", "помогите", "спаси", "помощь" }, "hear-help"),
        (new[] { "ксено", "тревога", "бегите", "опасно", "монстр", "чужие", "твари", "тварь", "атака", "предатель", "синдикат", "нюки", "зомби", "кровь", "убийца" }, "hear-warning"),
        (new[] { "как тебя зовут", "твое имя", "кто ты", "представься", "как звать" }, "hear-name"),
        (new[] { "где бар", "как пройти в бар", "где выпить" }, "hear-where-bar"),
        (new[] { "где мед", "где медбей", "где врач", "где лечат" }, "hear-where-med"),
        (new[] { "где ", "как пройти", "куда ", "дорога" }, "hear-where"),
        (new[] { "сигарет", "закурить", "прикурить", "курить", "сигаретку" }, "hear-cigarette"),
        (new[] { "выпить", "выпьем", "налей", "бухло", "пива", "пиво", "водки", "алкоголь" }, "hear-drink"),
        (new[] { "деньги", "денег", "монет", "кредит", "заплачу", "займи" }, "hear-money"),
        (new[] { "еда", "еды", "голоден", "голодн", "хлеб", "пожрать", "поесть" }, "hear-food"),
        (new[] { "работа", "работать", "профессия", "должность" }, "hear-job"),
        (new[] { "смена", "смену", "шифт", "раунд" }, "hear-shift"),
        (new[] { "купить", "продам", "куплю", "цена", "сколько стоит", "обмен", "торг" }, "hear-trade"),
        (new[] { "как дела", "как жизнь", "как ты", "как сам", "как оно" }, "hear-how-are-you"),
        (new[] { "что делаешь", "чем занят", "чем занимаешься" }, "hear-what-doing"),
        (new[] { "что нового", "слышал", "новости", "слухи" }, "hear-rumor"),
        (new[] { "стой", "замри", "не двигайся", "руки вверх" }, "hear-order-stop"),
        (new[] { "иди за мной", "за мной", "следуй", "пошли", "идем" }, "hear-order-follow"),
        (new[] { "привет", "здравств", "здаров", "добрый", "доброе", "добрая", "салют", "приветствую", "хай", "хэй" }, "hear-greet"),
        (new[] { "пока", "до свидан", "удачи", "прощай", "бывай" }, "hear-farewell"),
        (new[] { "спасибо", "благодарю", "спс" }, "hear-thanks"),
        (new[] { "прости", "извини", "простите", "извините", "сорян" }, "hear-sorry"),
        (new[] { "молодец", "красавчик", "отлично", "здорово", "круто", "классно" }, "hear-compliment"),
        (new[] { "хаха", "ахах", "лол", "смешно", "ржу", "шутка", "анекдот" }, "hear-joke"),
    };

    public static readonly Dictionary<string, string> Memory = new()
    {
        { "stolen-item", "{target} стащил у меня вещь в районе: {area}" },
        { "pulled-start", "{target} потащил меня силой в районе: {area}" },
        { "theft-seen", "Видел кражу ({target}) в районе: {area}" },
        { "hurt-heavy", "Меня сильно ранили в районе: {area}" },
        { "hurt-critical", "Я был на грани смерти в районе: {area}" },
        { "on-fire", "Я загорелся в районе: {area}" },
        { "starving", "Чуть не умер с голоду в районе: {area}" },
        { "parched", "Чуть не умер от жажды в районе: {area}" },
        { "fed", "Поел в районе: {area}" },
        { "quenched", "Напился в районе: {area}" },
        { "no-food", "Не нашел еды в районе: {area}" },
        { "weapon-grab", "Подобрал оружие в районе: {area}" },
        { "locker-found", "Нашел кое-что в шкафу в районе: {area}" },
        { "heal-done", "Подлечился в районе: {area}" },
        { "saw-corpse", "Нашел тело в районе: {area}" },
        { "saw-crit", "Видел умирающего в районе: {area}" },
        { "saw-burning", "Видел горящего человека в районе: {area}" },
        { "saw-armed-gun", "Видел вооруженного человека ({target}) в районе: {area}" },
        { "saw-friend", "Встретил друга {target} в районе: {area}" },
        { "saw-enemy", "Столкнулся с недругом {target} в районе: {area}" },
        { "saw-armed-threat", "Видел человека с оружием наготове ({target}) в районе: {area}" },
        { "saw-fight", "Видел драку в районе: {area}" },
        { "saw-kill", "Видел убийство в районе: {area}" },
        { "friend-attacked", "Видел, как избивали друга {target} в районе: {area}" },
        { "friend-killed", "Видел, как убили друга {target} в районе: {area}" },
        { "gunshot", "Слышал стрельбу в районе: {area}" },
        { "bang", "Слышал сильный грохот в районе: {area}" },
        { "attacked-person", "Меня ударил {target} в районе: {area}" },
        { "attacked-hostile", "На меня напало существо в районе: {area}" },
        { "hear-greet", "{target} поздоровался со мной в районе: {area}" },
        { "hear-threat", "{target} угрожал мне в районе: {area}" },
        { "hear-insult", "{target} оскорбил меня в районе: {area}" },
        { "hear-compliment", "{target} похвалил меня в районе: {area}" },
    };

    public static readonly Dictionary<string, string> CategoryNames = new()
    {
        { "cigpack", "пачка сигарет" },
        { "cigarette", "сигарета" },
        { "lighter", "зажигалка" },
        { "alcohol", "выпивка" },
        { "drink", "напиток" },
        { "food", "еда" },
        { "pill", "таблетки" },
        { "brutepack", "пакет для ушибов" },
        { "ointment", "мазь от ожогов" },
        { "gauze", "бинты" },
        { "medkit", "аптечка" },
        { "flashlight", "фонарик" },
        { "toolbox", "ящик с инструментами" },
        { "crowbar", "лом" },
        { "wrench", "гаечный ключ" },
        { "screwdriver", "отвертка" },
        { "welder", "сварка" },
        { "multitool", "мультитул" },
        { "gloves", "перчатки" },
        { "hat", "шляпа" },
        { "mask", "маска" },
        { "shoes", "ботинки" },
        { "suit", "скафандр" },
        { "bag", "рюкзак" },
        { "idcard", "ID-карта" },
        { "pda", "КПК" },
        { "cash", "деньги" },
        { "book", "книга" },
        { "paper", "бумага" },
        { "toy", "игрушка" },
        { "clown", "клоунская вещь" },
        { "janitor", "уборочный инвентарь" },
        { "extinguisher", "огнетушитель" },
        { "tank", "баллон" },
        { "grenade", "граната" },
        { "gun", "оружие" },
        { "melee", "оружие ближнего боя" },
        { "battery", "батарея" },
        { "cable", "кабель" },
        { "container", "склянка" },
        { "cards", "карты" },
        { "instrument", "инструмент" },
        { "camera", "камера" },
        { "radio", "рация" },
        { "peel", "скользкая вещь" },
        { "waterbucket", "ведро с водой" },
        { "cuffs", "наручники" },
        { "misc", "всякая мелочь" },
    };

    public static readonly string[] AddressWords =
    {
        "эй", "слышь", "слушай", "мужик", "мужчина", "парень", "девушка", "женщина", "бро", "друг", "дружище",
        "приятель", "товарищ", "коллега", "сэр", "мэм", "гражданин", "человек", "алло", "простите",
    };

    public static readonly Dictionary<string, string> AreaNames = new()
    {
        { "hallway", "коридор" },
        { "bar", "бар" },
        { "kitchen", "кухня" },
        { "botany", "ботаника" },
        { "cargo", "карго" },
        { "salvage", "утилизация" },
        { "engineering", "инженерный отдел" },
        { "atmos", "атмос" },
        { "medbay", "медбей" },
        { "science", "научный отдел" },
        { "security", "охрана" },
        { "bridge", "мостик" },
        { "dorms", "жилой блок" },
        { "library", "библиотека" },
        { "chapel", "часовня" },
        { "janitor", "кладовая уборщика" },
        { "theatre", "театр" },
        { "gym", "спортзал" },
        { "arrivals", "прибытие" },
        { "maintenance", "техтоннели" },
    };

    public static readonly string[] RefugeAreas =
    {
        "security", "bridge", "medbay", "dorms", "engineering", "science", "library", "chapel", "atmos", "kitchen",
        "botany", "cargo", "theatre", "gym",
    };

    public static readonly Dictionary<NeedKind, string[]> NeedAreas = new()
    {
        { NeedKind.Medicine, new[] { "medbay" } },
        { NeedKind.Food, new[] { "kitchen", "bar", "botany" } },
        { NeedKind.Drink, new[] { "kitchen", "bar" } },
        { NeedKind.Weapon, new[] { "security", "cargo", "engineering", "salvage", "maintenance" } },
        { NeedKind.Alcohol, new[] { "bar" } },
        { NeedKind.Cigarette, new[] { "bar", "dorms", "maintenance" } },
        { NeedKind.Lighter, new[] { "bar", "dorms", "maintenance", "engineering" } },
        { NeedKind.Cuffs, new[] { "security", "maintenance", "cargo" } },
        { NeedKind.Peel, new[] { "kitchen", "botany", "theatre", "janitor" } },
        { NeedKind.WaterBucket, new[] { "janitor", "kitchen" } },
    };

    public static string AreaName(string area)
    {
        return AreaNames.GetValueOrDefault(area, area);
    }

    public static readonly string[] Areas =
    {
        "hallway", "bar", "kitchen", "botany", "cargo", "salvage", "engineering", "atmos", "medbay", "science",
        "security", "bridge", "dorms", "library", "chapel", "janitor", "theatre", "gym", "arrivals", "maintenance",
    };

    public static readonly string[] AlertIds = { "green", "blue", "violet", "yellow", "red", "gamma", "delta", "epsilon" };

    public static string Classify(string prototypeId)
    {
        var id = prototypeId.ToLowerInvariant();
        foreach (var (key, category) in ItemKeywords)
        {
            if (id.Contains(key))
                return category;
        }

        return string.Empty;
    }

    public static bool IsAlcohol(string prototypeId)
    {
        var id = prototypeId.ToLowerInvariant();
        if (id.Contains("soda") || id.Contains("juice") || id.Contains("cola") || id.Contains("water") || id.Contains("milk") || id.Contains("coffee") || id.Contains("tea"))
            return false;

        foreach (var key in AlcoholKeywords)
        {
            if (id.Contains(key))
                return true;
        }

        return false;
    }
}
