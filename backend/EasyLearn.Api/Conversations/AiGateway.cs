namespace EasyLearn.Api.Conversations;

internal interface IAiGateway
{
    string ContinueLesson(LessonContext context, string answer, long position);
}

// Only local computation is permitted inside the message transaction.
internal sealed class DemoGateway : IAiGateway
{
    public string ContinueLesson(LessonContext context, string answer, long position) =>
        DemoTeacher.NextTask(context.Kind, context.ExplanationLanguage, position);
}
