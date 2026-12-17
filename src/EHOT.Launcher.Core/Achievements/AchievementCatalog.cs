namespace EHOT.Launcher.Core.Achievements;

/// <summary>
/// Одно достижение из ванильного Minecraft. Лаунчер показывает только этот каталог:
/// достижения модов остаются в файле мира, но не заливаются в профиль EHOT и не засоряют страницу.
/// </summary>
public sealed record AchievementDefinition(
    string Id,
    string Title,
    string Description,
    string Icon,
    string Group);

/// <summary>
/// Каталог ванильных достижений (advancement ID → русский заголовок).
/// ID — ровно те, что Minecraft пишет в saves/&lt;мир&gt;/advancements/&lt;uuid&gt;.json.
/// </summary>
public static class AchievementCatalog
{
    public static IReadOnlyList<AchievementDefinition> All { get; } =
    [
        // ── История ──────────────────────────────────────────────────────────
        new("minecraft:story/root", "Начало пути", "Открыть вкладку достижений", "🌱", "История"),
        new("minecraft:story/mine_stone", "Каменный век", "Добыть камень киркой", "⛏", "История"),
        new("minecraft:story/upgrade_tools", "Достать кирку получше", "Улучшить кирку", "⛏", "История"),
        new("minecraft:story/smelt_iron", "Железо", "Выплавить железный слиток", "🔥", "История"),
        new("minecraft:story/lava_bucket", "Горячая штучка", "Наполнить ведро лавой", "🪣", "История"),
        new("minecraft:story/iron_tools", "Не только железо", "Создать железную кирку", "⚒", "История"),
        new("minecraft:story/deflect_arrow", "Спасибо, не надо", "Отразить снаряд щитом", "🛡", "История"),
        new("minecraft:story/form_obsidian", "Ледяное ведро", "Добывать обсидиан", "🧊", "История"),
        new("minecraft:story/mine_diamond", "Алмазы!", "Добыть алмаз", "💎", "История"),
        new("minecraft:story/enter_the_nether", "Нам нужно глубже", "Войти в Незер", "🔥", "История"),
        new("minecraft:story/shiny_gear", "Укрыться алмазами", "Надеть алмазную броню", "💎", "История"),
        new("minecraft:story/enchant_item", "Чародей", "Зачаровать предмет", "✨", "История"),
        new("minecraft:story/cure_zombie_villager", "Зомби-доктор", "Вылечить зомби-жителя", "🧟", "История"),
        new("minecraft:story/follow_ender_eye", "Следовать за глазом", "Последовать за глазом Края", "👁", "История"),
        new("minecraft:story/enter_the_end", "Конец?", "Войти в Край", "🌌", "История"),

        // ── Незер ─────────────────────────────────────────────────────────────
        new("minecraft:nether/root", "Незер", "Открыть вкладку Незера", "🔥", "Незер"),
        new("minecraft:nether/return_to_sender", "Вернуть отправителю", "Убить гаста его же сгустком", "🔮", "Незер"),
        new("minecraft:nether/find_bastion", "Ужасная крепость", "Найти бастион", "🏰", "Незер"),
        new("minecraft:nether/obtain_ancient_debris", "Скрытые глубины", "Добыть древние обломки", "🧱", "Незер"),
        new("minecraft:nether/fast_travel", "Пузырь подпространства", "Преодолеть 7 км через портал", "🌀", "Незер"),
        new("minecraft:nether/find_fortress", "Крепость в Незере", "Найти крепость Незера", "🏰", "Незер"),
        new("minecraft:nether/uneasy_alliance", "Непростой союз", "Привести гаста в обычный мир", "👾", "Незер"),
        new("minecraft:nether/create_beacon", "Маяк", "Создать и установить маяк", "🗼", "Незер"),
        new("minecraft:nether/create_full_beacon", "Маяк на полную", "Установить маяк 4 уровня", "🗼", "Незер"),
        new("minecraft:nether/charge_respawn_anchor", "Не смерть, а сон", "Зарядить якорь возрождения", "⚓", "Незер"),
        new("minecraft:nether/ride_strider", "Это лодка?", "Прокатиться на лавомерке", "🦎", "Незер"),
        new("minecraft:nether/distract_piglin", "Отвлекающий манёвр", "Отвлечь пиглина золотом", "🐷", "Незер"),

        // ── Край ──────────────────────────────────────────────────────────────
        new("minecraft:end/root", "Край", "Открыть вкладку Края", "🌌", "Край"),
        new("minecraft:end/kill_dragon", "Освободить Край", "Победить дракона Края", "🐉", "Край"),
        new("minecraft:end/dragon_egg", "Следующее поколение", "Забрать яйцо дракона", "🥚", "Край"),
        new("minecraft:end/enter_end_gateway", "Далёкий город", "Войти в портал Края", "🌀", "Край"),
        new("minecraft:end/find_end_city", "Город в конце игры", "Найти город Края", "🏙", "Край"),
        new("minecraft:end/elytra", "Небо — не предел", "Найти элитры", "🪶", "Край"),
        new("minecraft:end/levitate", "Левитация", "Парить в воздухе 50 блоков", "🎈", "Край"),

        // ── Приключения ───────────────────────────────────────────────────────
        new("minecraft:adventure/root", "Приключения", "Открыть вкладку приключений", "🗺", "Приключения"),
        new("minecraft:adventure/kill_a_mob", "Охотник на монстров", "Убить враждебного моба", "⚔", "Приключения"),
        new("minecraft:adventure/trade", "Честная сделка", "Обменяться с жителем", "💰", "Приключения"),
        new("minecraft:adventure/honey_block_slide", "Сладкая ловушка", "Проехать по медовому блоку", "🍯", "Приключения"),
        new("minecraft:adventure/ol_betsy", "Старая Бетси", "Выстрелить из арбалета", "🏹", "Приключения"),
        new("minecraft:adventure/sleep_in_bed", "Сладких снов", "Проспать ночь в кровати", "🛏", "Приключения"),
        new("minecraft:adventure/hero_of_the_village", "Герой деревни", "Отбить набег разбойников", "🛡", "Приключения"),
        new("minecraft:adventure/whos_the_pillager_now", "А теперь кто разбойник?", "Убить разбойника арбалетом", "🏹", "Приключения"),
        new("minecraft:adventure/two_birds_one_arrow", "Две птицы одной стрелой", "Убить двух фантомов одной стрелой", "🏹", "Приключения"),
        new("minecraft:adventure/arbalistic", "Арбалетчик", "Убить пять мобов одним выстрелом", "🏹", "Приключения"),
        new("minecraft:adventure/adventure_time", "Время приключений", "Найти все биомы", "🗺", "Приключения"),
        new("minecraft:adventure/kill_all_mobs", "Истребитель монстров", "Убить всех враждебных мобов", "⚔", "Приключения"),
        new("minecraft:adventure/totem_of_undying", "Побег из смерти", "Использовать тотем бессмертия", "🔮", "Приключения"),
        new("minecraft:adventure/summon_iron_golem", "Железный друг", "Создать железного голема", "🤖", "Приключения"),
        new("minecraft:adventure/avoid_vibration", "Тихий шаг", "Пробраться мимо стража", "🤫", "Приключения"),
        new("minecraft:adventure/spyglass_at_dragon", "Это дракон?", "Рассмотреть дракона в подзорную трубу", "🔭", "Приключения"),
        new("minecraft:adventure/very_very_frightening", "Очень, очень страшно", "Ударить молнией жителя", "⚡", "Приключения"),
        new("minecraft:adventure/play_jukebox_in_meadows", "Песня лугов", "Включить музыкальный автомат на лугу", "🎵", "Приключения"),
        new("minecraft:adventure/fall_from_world_height", "Падение с высоты", "Упасть с большой высоты и выжить", "🪂", "Приключения"),

        // ── Хозяйство ─────────────────────────────────────────────────────────
        new("minecraft:husbandry/root", "Хозяйство", "Открыть вкладку хозяйства", "🌾", "Хозяйство"),
        new("minecraft:husbandry/breed_an_animal", "Пара", "Размножить животных", "🐾", "Хозяйство"),
        new("minecraft:husbandry/tame_an_animal", "Лучший друг", "Приручить животное", "🐕", "Хозяйство"),
        new("minecraft:husbandry/fishy_business", "Рыбное дело", "Поймать рыбу", "🎣", "Хозяйство"),
        new("minecraft:husbandry/silk_touch_nest", "Пчелиный гость", "Аккуратно взять пчелиные соты", "🐝", "Хозяйство"),
        new("minecraft:husbandry/plant_seed", "Посевная", "Посадить семя", "🌱", "Хозяйство"),
        new("minecraft:husbandry/bred_all_animals", "По паре", "Размножить всех животных", "🐾", "Хозяйство"),
        new("minecraft:husbandry/balanced_diet", "Сбалансированная диета", "Съесть всё съедобное", "🍎", "Хозяйство"),
        new("minecraft:husbandry/break_diamond_hoe", "Серьёзная преданность", "Полностью израсходовать алмазную мотыгу", "🪓", "Хозяйство"),
        new("minecraft:husbandry/obtain_netherite_hoe", "Незеритовая мотыга", "Создать незеритовую мотыгу", "🪓", "Хозяйство"),
        new("minecraft:husbandry/wax_on", "Воском", "Покрыть медный блок воском", "🕯", "Хозяйство"),
        new("minecraft:husbandry/wax_off", "Снять воск", "Очистить медный блок", "🪶", "Хозяйство"),
        new("minecraft:husbandry/axolotl_in_a_bucket", "Аксолотль в ведре", "Поймать аксолотля в ведро", "🪣", "Хозяйство"),
        new("minecraft:husbandry/froglights", "Лягушачий свет", "Получить светлячок от лягушки", "🐸", "Хозяйство")
    ];

    private static readonly Dictionary<string, AchievementDefinition> ById =
        All.ToDictionary(item => item.Id, StringComparer.Ordinal);

    public static AchievementDefinition? Find(string id)
        => ById.GetValueOrDefault(id);

    public static bool IsKnown(string id) => ById.ContainsKey(id);

    /// <summary>
    /// Оставляет только известные каталогу ID, убирает повторы и сохраняет порядок каталога.
    /// </summary>
    public static IReadOnlyList<string> Normalize(IEnumerable<string> ids)
    {
        var set = new HashSet<string>(ids, StringComparer.Ordinal);
        return All.Where(item => set.Contains(item.Id)).Select(item => item.Id).ToArray();
    }
}
