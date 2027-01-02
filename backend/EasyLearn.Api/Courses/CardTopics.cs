namespace EasyLearn.Api.Courses;

// These IDs are permanent. A course owns its copy of each card, including its edits and schedule.
// Never reuse an ID or remove its source mapping when revising the catalog.
internal static class CardTopics
{
    internal sealed record Prompt(Guid Id, string Front, string Back, string Context);
    internal sealed record Topic(string Id, string TitleRu, string TitleEn, Prompt[] Cards);

    internal static readonly Topic[] Catalog =
    [
        new("hotel", "В отеле", "At the hotel",
        [
            new(new("f8c1ceca-106f-4a1e-a773-5398a3b3bc03"), "У меня забронирован номер.", "I have a reservation.",
                "Hi, I have a reservation under the name Taylor."),
            new(new("2cee9057-ab8b-445e-a374-404c8e2cddbb"), "Можно заселиться пораньше?", "Can I check in early?",
                "My flight arrives at nine. Can I check in early?"),
            new(new("a2b86d4b-f878-461f-94e1-1e29948084d3"), "Завтрак включён в стоимость?", "Is breakfast included?",
                "Is breakfast included in the room rate?"),
            new(new("0780bbb4-25c8-4024-b804-fdd211aece62"), "Можно ещё одно полотенце?", "Could I have another towel?",
                "Could I have another towel for room 205, please?"),
            new(new("770cd1d9-fe89-4fcc-85f7-117933c01df3"), "Во сколько нужно освободить номер?", "What time is check-out?",
                "What time is check-out tomorrow?"),
            new(new("ea735d97-6fc0-440b-8787-7ad42a67e314"), "Можно оставить здесь багаж?", "Can I leave my luggage here?",
                "Can I leave my luggage here until my train leaves?")
        ]),
        new("cafe", "В кафе", "At the café",
        [
            new(new("f8363edd-de15-42a8-8744-41d9fe7a391e"), "Столик на двоих, пожалуйста.", "A table for two, please.",
                "We'd like a table for two, please. Is there one outside?"),
            new(new("1f95b12c-d419-4a5d-b5e7-aa0f9ab17fba"), "Что вы посоветуете?", "What do you recommend?",
                "I love spicy food. What do you recommend?"),
            new(new("18d2deb7-5de5-428c-948a-c8b3f0710332"), "Мне, пожалуйста, кофе с молоком.", "I'd like a coffee with milk, please.",
                "I'd like a coffee with milk and a slice of cake, please."),
            new(new("71adff8e-885a-47a0-9a97-5189a4ccf731"), "В этом блюде есть орехи?", "Does this dish contain nuts?",
                "Does this dish contain nuts? I have an allergy."),
            new(new("9af0b5f0-ae88-4d27-ab03-cbf70f58e659"), "Можно это с собой?", "Can I get this to go?",
                "Can I get this to go? I'm in a hurry."),
            new(new("85807e00-3588-4806-be7b-030aebbe7c8c"), "Можно счёт, пожалуйста?", "Could we have the bill, please?",
                "That was delicious. Could we have the bill, please?")
        ]),
        new("travel", "В поездке", "Travelling",
        [
            new(new("78814517-3b3f-4314-bc94-b2d3579c39ac"), "Где ближайшая остановка автобуса?", "Where is the nearest bus stop?",
                "Excuse me, where is the nearest bus stop?"),
            new(new("fb7be2b1-edf2-4b68-9543-daa74bc73577"), "Один билет в один конец, пожалуйста.", "A one-way ticket, please.",
                "I'd like a one-way ticket to Brighton, please."),
            new(new("a3f13d37-af9d-4e8c-a9af-5cd03287b71c"), "С какой платформы отправляется поезд?", "Which platform does the train leave from?",
                "Which platform does the train to London leave from?"),
            new(new("79f5538b-02ee-4cf9-aa49-7056b9dfaeee"), "Это место свободно?", "Is this seat free?",
                "Is this seat free, or are you saving it for someone?"),
            new(new("df732712-961a-423d-af4a-5c1cdfe08df5"), "Мне нужно делать пересадку?", "Do I need to change trains?",
                "Do I need to change trains in Leeds?"),
            new(new("717dc73c-b7b0-4d66-b283-6499f31a0e4c"), "Сколько времени занимает поездка?", "How long does the journey take?",
                "How long does the journey take by bus?")
        ])
    ];

    private static readonly Dictionary<Guid, Topic> ByCard = Catalog
        .SelectMany(topic => topic.Cards.Select(card => (card.Id, topic)))
        .ToDictionary(pair => pair.Id, pair => pair.topic);

    internal static Topic? ForCard(Guid id) => ByCard.GetValueOrDefault(id);
}
