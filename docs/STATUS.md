# EasyLearn · состояние проекта

- **Текущий этап и сценарий** — E4.4. Локально расширены урок и экран «Сегодня» для компьютеров. Владелец подтвердил работу опубликованного сайта. [EasyLearn](https://easylearn-lac.vercel.app) опубликован на Vercel Hobby из frontend на e610805 через API без автодеплоя из Git.
- **Проверено локально** — npm run build:vercel, форма входа в Chromium на /#/import, 28 Vitest, 34 Playwright. При открытой памяти на экране 1920 px ширина истории выросла с 593 до 950 px, на 360 px осталась 298 px. В предыдущей проверке API прошли 124 xUnit.
- **Проверено в облаке** — Supabase Auth принял публичный ключ, регистрация закрыта, .NET получил ключ ES256. Владелец подтвердил 13 таблиц с RLS через SQL Editor. Render после подключения сертификата вернул 200 на /health/live и /health/ready, 401 на /api/courses без токена и с некорректным токеном. dev на e610805, [CI](https://github.com/faaazy/EasyLearn/actions/runs/52729910982) прошёл, включая 33 Playwright. Vercel выполнил build:vercel и назначил домен production. main на 303d18d.
- **Как воспроизвести** — README.md и decisions/0019-render.md. Браузерные проверки входа из frontend через `npm run e2e -- --project auth` с запущенным PostgreSQL.
- **Заглушки** — в пяти сценариях входа Supabase имитируется. Четыре используют имитацию API, синхронизация проверена с локальным API и владельцем Development. E3 остаётся незавершённым, Gemini и OpenRouter проверены через имитации. Внешняя передача отключена, бюджет 0 USD.
- **Открытые решения и блокеры** — Доступ через Data API, отказ другому действительному пользователю и запись владельца в облаке пока не подтверждены.
- **Следующая задача** — согласовать push в dev и обновление Vercel, проверить прокси, вход и чтение синтетического курса на втором устройстве.
- **Связанные файлы** — IMPLEMENTATION_PLAN.md §4–5, decisions/0016–0019, frontend/vercel.json, render.yaml, backend/EasyLearn.Api/Dockerfile, .github/workflows/ci.yml.
