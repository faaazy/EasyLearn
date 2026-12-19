using System.Globalization;
using Microsoft.AspNetCore.Http.HttpResults;

namespace EasyLearn.Api;

internal static class ApiError
{
    internal static ProblemHttpResult Create(int status, string ru, string en) =>
        TypedResults.Problem(statusCode: status,
            title: CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ru" ? ru : en);

    internal static ProblemHttpResult ForStatus(int status) => status switch
    {
        400 => Create(status, "Проверьте параметры запроса.", "Check the request parameters."),
        401 => Create(status, "Требуется вход.", "Sign in to continue."),
        404 => Create(status, "Данные не найдены.", "Data not found."),
        503 => Create(status, "База данных недоступна.", "Database unavailable."),
        _ => Create(status, "Запрос не выполнен.", "Request failed.")
    };
}
