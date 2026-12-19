# EasyLearn

Локальный прототип курса английского. Нужны .NET SDK 10, Docker Compose v2, Node.js 24 и npm. Команды выполняются из корня репозитория в Bash. В Development используется один тестовый владелец. Работайте только с синтетическими данными, не открывайте порты наружу.

## Запуск

В первом терминале запустите PostgreSQL и API.

```bash
docker compose up -d --wait
set -a
source .env.example
set +a
dotnet run --project backend/EasyLearn.Api --no-launch-profile
```

Миграции и курс English for travel создаются автоматически. В другом терминале проверьте готовность и запустите интерфейс.

```bash
curl -fsS http://127.0.0.1:5180/health/live
curl -fsS http://127.0.0.1:5180/health/ready
cd frontend
npm ci
npm run dev
```

Откройте http://127.0.0.1:5173/ в локальном браузере. Переключите RU/EN, выберите «Продолжить занятие». Контракт API доступен в Development по http://127.0.0.1:5180/openapi/v1.json.

Остановка серверов — Ctrl+C. Из корня выполните `docker compose stop`. Именованный том сохраняет курсы.

## Проверки

Оставьте PostgreSQL работающим. xUnit создаёт и удаляет собственную временную БД на сервере Compose.

```bash
dotnet build backend -c Release
dotnet test backend -c Release --no-build
cd backend
dotnet tool restore
ASPNETCORE_ENVIRONMENT=Development dotnet ef migrations has-pending-model-changes --project EasyLearn.Api --configuration Release --no-build
cd ../frontend
npm ci
npm run build
npm test
npx playwright install chromium
npm run e2e
```

Если Chromium уже установлен в Linux, вместо последних двух команд используйте `CHROMIUM_PATH=/usr/bin/chromium npm run e2e`.

Playwright сам запускает сборку, интерфейс на 5174 и API на 5181. Для синтетических сценариев используется отдельная БД `easylearn_e2e` в томе Compose и новый тестовый владелец при каждом запуске.

## Проверка занятия

В «Курсах» создайте курс, выберите язык объяснений. В «Памяти курса» сохраните методику и заметку. Отправьте реплику в «Грамматике», переключитесь на «Основной урок» и сравните истории. Вернитесь в «Грамматику» и обновите страницу. Последнее задание доступно также на экране «Сегодня». Ответы демонстрационные, без внешнего ИИ.
