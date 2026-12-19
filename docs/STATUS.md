# EasyLearn · состояние проекта

- **Текущий этап и сценарий** — E0 и локальная E1 готовы. «Сегодня» → English for travel или «Курсы» → новый курс. На «Сегодня» видна последняя ветка. Обложка сохраняется в браузере для каждого курса. В «Курсах» доступны все три диалога напрямую.
- **Проверено локально** — PostgreSQL 17 в Compose, миграция и seed, health/live и ready, OpenAPI, .NET Release, EF без расхождений, npm ci и сборка. Прошли 12 xUnit, 1 Vitest и 7 Playwright в Chromium, включая изоляцию, перезапуск API, обрывы связи, RU/EN, фокус, контраст и ширину 360/768/1280 px.
- **Проверено в облаке** — редизайн проверен в Codex. [GitHub Actions на 7d99044](https://github.com/faaazy/EasyLearn/actions/runs/50533675302) прошёл, включая сборку Docker-образа API. Внешнего развёртывания не было.
- **Как воспроизвести** — см. AGENTS.md для PATH в Codex, затем README.md. Из корня docker compose up -d --wait, API в Development и npm run dev в frontend. Проверки через dotnet test backend, в frontend npm test и npm run e2e.
- **Заглушки** — тестовый владелец только в Development, детерминированные демо-ответы без ИИ. Использовать только синтетические данные.
- **Открытые решения и блокеры** — локальная сборка Docker-образа API в Codex упиралась в 403 от MCR. Для разработки используем SDK. До Auth не открывать доступ извне. Push в dev только после подтверждения владельца.
- **Следующая задача** — E2, локальный разбор синтетического JSON. Из двух чатов с развилкой показать выбранную активную ветку в порядке сообщений, выявить повреждённую связь, исключить сетевую передачу архива.
- **Связанные файлы** — IMPLEMENTATION_PLAN.md §5, decisions/0001-local.md и 0002-conversation-state.md, frontend/src/{App,Workspace,Memory,Chat}.tsx, backend/EasyLearn.Api/{Courses,Conversations,Data}.
