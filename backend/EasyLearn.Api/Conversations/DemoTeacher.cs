namespace EasyLearn.Api.Conversations;

internal static class DemoTeacher
{
    internal static string NextTask(string kind, string language, long position)
    {
        var ru = language == "ru";
        var first = position / 2 % 2 == 0;
        return (kind, first) switch
        {
            ("lesson", true) => ru
                ? "Спросите по-английски, во сколько начинается завтрак."
                : "Ask what time breakfast starts.",
            ("lesson", false) => ru
                ? "Вежливо попросите карту города. Начните с Could I have…"
                : "Politely ask for a city map. Start with Could I have…",
            ("grammar", true) => ru
                ? "Поставьте глагол в прошедшее время: Yesterday we ___ (visit) a museum."
                : "Use the past tense: Yesterday we ___ (visit) a museum.",
            ("grammar", false) => ru
                ? "Превратите утверждение в вопрос: The train leaves at six."
                : "Turn this sentence into a question: The train leaves at six.",
            ("speaking", true) => ru
                ? "Прочитайте вопрос вслух и напишите ответ: Where are you travelling next?"
                : "Read the question aloud and write your answer: Where are you travelling next?",
            ("speaking", false) => ru
                ? "Произнесите вслух и напишите, как вы попросите вызвать такси."
                : "Say aloud and write how you would ask someone to call a taxi.",
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
    }
}
