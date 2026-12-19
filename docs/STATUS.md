# EasyLearn · состояние проекта

- **Текущий этап и сценарий** — E0 и локальная E1 готовы. «Сегодня» → English for travel или «Курсы» → новый курс. Методика и заметка общие, у каждой из трёх веток своя история и последнее задание.
- **Проверено локально** — PostgreSQL 17 в Compose, миграция и seed, health/live и ready, OpenAPI, .NET Release, EF без расхождений, npm ci и сборка. Прошли 12 xUnit, 1 Vitest и 5 Playwright в Chromium, включая изоляцию, перезапуск API, обрывы связи, RU/EN, фокус, контраст и ширину 360/1280 px.
- **Проверено в облаке** — только локальные процессы в среде Codex. GitHub Actions подготовлен, удалённый запуск и хостинг не проверены. Публикации не было.
- **Как воспроизвести** — см. AGENTS.md для PATH в Codex, затем README.md. Из корня docker compose up -d --wait, API в Development и npm run dev в frontend. Проверки через dotnet test backend, в frontend npm test и npm run e2e.
- **Заглушки** — тестовый владелец только в Development, детерминированные демо-ответы без ИИ. Использовать только синтетические данные.
- **Открытые решения и блокеры** — MCR вернул 403 при загрузке базового образа API. Повторить docker build -t easylearn-api:local backend/EasyLearn.Api при доступе к реестру. Запуск через SDK работает. До Auth не открывать доступ извне.
- **Следующая задача** — E2, локальный разбор синтетического JSON. Из двух чатов с развилкой показать выбранную активную ветку в порядке сообщений, выявить повреждённую связь, исключить сетевую передачу архива.
- **Связанные файлы** — IMPLEMENTATION_PLAN.md §5, decisions/0001-local.md и 0002-conversation-state.md, frontend/src/{App,Workspace,Memory,Chat}.tsx, backend/EasyLearn.Api/{Courses,Conversations,Data}.
