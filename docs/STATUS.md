# EasyLearn · состояние проекта

- **Текущий этап и сценарий** — E4.4. API на Render готов. Локально подготовлена защищённая сборка Vercel с проксированием /api и /health на Render.
- **Проверено локально** — npm run build:vercel, форма входа в Chromium на /#/import, 28 Vitest, 5 Playwright auth. В предыдущей проверке API прошли 124 xUnit.
- **Проверено в облаке** — Supabase Auth принял публичный ключ, регистрация закрыта, .NET получил ключ ES256. Владелец подтвердил 13 таблиц с RLS через SQL Editor. Render после подключения сертификата вернул 200 на /health/live и /health/ready, 401 на /api/courses без токена и с некорректным токеном. dev на d7a4f3e, [CI](https://github.com/faaazy/EasyLearn/actions/runs/52726643800) прошёл. main на 303d18d.
- **Как воспроизвести** — README.md и decisions/0019-render.md. Браузерные проверки входа из frontend через `npm run e2e -- --project auth` с запущенным PostgreSQL.
- **Заглушки** — в пяти сценариях входа Supabase имитируется. Четыре используют имитацию API, синхронизация проверена с локальным API и владельцем Development. E3 остаётся незавершённым, Gemini и OpenRouter проверены через имитации. Внешняя передача отключена, бюджет 0 USD.
- **Открытые решения и блокеры** — требуются подтверждения push и публикации Vercel. Доступ через Data API, отказ другому действительному пользователю и запись владельца в облаке пока не подтверждены.
- **Следующая задача** — проверить CI после push в dev, развернуть frontend на Vercel, проверить прокси, вход и чтение синтетического курса на втором устройстве.
- **Связанные файлы** — IMPLEMENTATION_PLAN.md §4–5, decisions/0016–0019, frontend/vercel.json, render.yaml, backend/EasyLearn.Api/Dockerfile, .github/workflows/ci.yml.
