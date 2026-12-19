using Microsoft.EntityFrameworkCore;

namespace EasyLearn.Api.Data;

internal static class DevelopmentData
{
    internal static async Task InitializeAsync(LearningDb db, CancellationToken ct)
    {
        await db.Database.MigrateAsync(ct);
        if (await db.Courses.AnyAsync(ct))
            return;

        var course = Course.Create(db.OwnerId, "English for travel", "ru");
        course.Profile.Method = "Короткие диалоги о путешествиях. Разбираем по одной ошибке за раз.";
        course.Profile.Note = "Хочу уверенно общаться в аэропорту и отеле.";

        var lesson = course.Conversations.Single(c => c.Kind == "lesson");
        lesson.Append("Вы на стойке регистрации в отеле. Скажите по-английски, что у вас забронирован номер.");
        lesson.Append("Hi! I have a reservation.", Guid.NewGuid());
        lesson.Append("Уточните, на чьё имя забронирован номер. Начните с It’s under the name…");
        course.Conversations.Single(c => c.Kind == "grammar")
            .Append("Выберите артикль для первого упоминания отеля: We booked ___ hotel near the airport.");
        course.Conversations.Single(c => c.Kind == "speaking")
            .Append("Произнесите вслух и напишите ответ сотруднику отеля: How was your flight?");

        db.Courses.Add(course);
        await db.SaveChangesAsync(ct);
    }
}
