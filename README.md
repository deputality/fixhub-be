# FixHub: backend

Серверная часть платформы FixHub для поиска и заказа услуг местных мастеров (ремонт техники, клининг, сантехника, репетиторство, фотография). Реализована как REST API на ASP.NET Core, чат работает через SignalR.

Фронтенд находится в отдельном репозитории: fixhub-fe.

## Технологии

- C#, ASP.NET Core Web API (.NET 9)
- Entity Framework Core 9 + Npgsql
- PostgreSQL 16 (в Docker)
- Аутентификация: JWT, пароли хранятся в виде хеша (PasswordHasher)
- Логирование: Serilog (консоль и файлы `logs/`)
- Чат и уведомления в реальном времени: SignalR (`/hubs/chat`)
- Документация API: Swagger (Swashbuckle)
- Тесты: xUnit (unit и интеграционные)
- Контейнеризация: Docker, Docker Compose

## Быстрый старт (Docker)

Нужен только Docker Desktop. Из корня репозитория:

```
cp .env.example .env
docker compose up --build -d
```

В `.env.example` лежат значения для разработки (`Development`). Без файла `.env` compose не запустится: секреты намеренно не имеют значений по умолчанию.

Compose поднимает PostgreSQL и API. При старте приложение само применяет миграции и создаёт администратора. Проверить состояние:

```
docker compose ps
docker compose logs -f api
```

Swagger: http://localhost:8080/swagger
Проверка работы: http://localhost:8080/health (ответ `{"status":"ok"}`).

Предупреждение `Failed to determine the https port for redirect` в логе при локальном запуске не мешает работе: контейнер слушает только HTTP.

### Тестовые данные

Скрипт `db/seed.sql` рассчитан на пустую базу (после миграций). Загрузка:

```
docker compose exec -T db psql -U fixhub -d fixhub -v ON_ERROR_STOP=1 < db/seed.sql
```

Команда с `<` работает в cmd и bash, но не в PowerShell.

В скрипте у тестовых аккаунтов почта уже подтверждена, а мастера прошли настройку профиля, поэтому они сразу видны в каталоге.

В базе появятся пользователи всех ролей, категории (в том числе вложенные), услуги (одна скрыта), заказы в разных статусах, отзывы (один скрыт администратором) и позиции в корзине.

| Роль | Email | Пароль |
|---|---|---|
| Админ | admin@fixhub.local | Admin12345 |
| Клиент | client1@fixhub.test | Test12345 |
| Мастер | master1@fixhub.test | Test12345 |
| Заблокированный клиент | blocked@fixhub.test | Test12345 |

Остальные учётные записи смотри в `db/seed.sql`.

### Остановка

```
docker compose down        # остановить, данные сохраняются
docker compose down -v     # остановить и удалить данные базы
```

### Настройка через переменные окружения

Задаются в файле `.env` рядом с `docker-compose.yml` (образец: `.env.example`).

| Переменная | По умолчанию | Назначение |
|---|---|---|
| `ASPNETCORE_ENVIRONMENT` | `Production` | для разработки `Development` (включает Swagger и разрешает стандартные секреты), на сервере `Production` |
| `POSTGRES_PASSWORD` | обязательно | пароль базы данных |
| `JWT_KEY` | обязательно | ключ подписи JWT, не короче 32 символов |
| `ADMIN_PASSWORD` | обязательно | пароль администратора, создаваемого при первом запуске |
| `APP_BASE_URL` | `http://localhost:5173` | адрес сайта для ссылок в письмах |
| `GOOGLE_CLIENT_ID` | пусто | вход через Google |
| `TRUSTED_PROXY_NETWORK` | пусто | сеть обратного прокси, например `172.16.0.0/12` |
| `SMTP_HOST`, `SMTP_PORT`, `SMTP_SSL`, `SMTP_USER`, `SMTP_PASSWORD`, `SMTP_FROM` | пусто, 587, true | отправка писем; без `SMTP_HOST` письма только пишутся в лог |

Значения из `.env.example` подходят только для разработки. Вне `Development` приложение не запустится со стандартным `JWT_KEY`
и не создаст администратора со стандартным паролем. Пароль уже созданного администратора изменение переменной не меняет.

Фото хранятся в volume `uploads`, документы мастеров в `private_uploads`; они переживают пересборку контейнера.
`docker compose down -v` удалит и их.

**CORS.** Фронтенду из другого источника разрешён адрес из `App:BaseUrl`. Чтобы разрешить другие, задай `Cors:AllowedOrigins`
(в `appsettings.json` или переменными `Cors__AllowedOrigins__0`, `Cors__AllowedOrigins__1`).
В разработке запросы идут через прокси Vite, и CORS не задействован.

## Запуск для разработки (без контейнера API)

Требования: .NET SDK 9, Docker Desktop, инструмент миграций `dotnet tool install --global dotnet-ef`.

```
docker compose stop api
docker compose up -d db
cd FixHub.Api
dotnet ef database update
dotnet run --urls http://localhost:8080
```

Порт 8080 ожидает фронтенд. Swagger: http://localhost:8080/swagger.
Без `--urls` используются адреса из `Properties/launchSettings.json` (http://localhost:5239).

Настройки лежат в `FixHub.Api/appsettings.json`:

| Раздел | Назначение |
|---|---|
| `ConnectionStrings:Default` | строка подключения к PostgreSQL |
| `Jwt` | ключ подписи, издатель, аудитория, срок жизни токена (минуты) |
| `Admin` | email и пароль администратора, создаваемого при первом запуске |
| `App:BaseUrl` | адрес сайта |
| `Auth:RequireEmailConfirmation` | требовать подтверждение почты (по умолчанию `true`) |
| `Auth:RequirePerformerSetup` | требовать от мастера чек-лист (по умолчанию `true`) |
| `Smtp`, `Google` | почта и вход через Google |
| `Security:MaxLoginAttempts`, `Security:LockoutMinutes` | защита входа от перебора (5 попыток, 15 минут) |
| `RateLimit` | лимиты запросов, см. «Безопасность» |
| `Schedule:UtcOffsetHours` | часовой пояс расписания мастеров, смещение от UTC (по умолчанию `3`) |
| `UploadsCleanup:Enabled`, `:IntervalMinutes`, `:MinAgeHours` | удаление фото из `uploads`, на которые нет ссылок в базе (выключено; 360 минут; файлы младше 24 часов не трогаются) |
| `Proxy:TrustedNetwork` | сеть обратного прокси |
| `Database:MigrateOnStartup` | применять миграции при старте (в Docker включено) |

## Тесты

```
docker compose up -d db
dotnet test FixHub.sln
```

Интеграционные тесты работают на временной базе, рабочая база не затрагивается. Для них должен быть запущен PostgreSQL.

## Роли

| Роль | Возможности |
|---|---|
| Гость | каталог с рейтингами и отзывами, страницы мастеров, регистрация, вход |
| Client | корзина и быстрый заказ, свои заказы, заявки на цену, избранное, отзывы, жалобы, чат, уведомления |
| Performer | услуги, портфолио, расписание, заказы, предложения по заявкам, ответы на отзывы, документы на проверку, статистика, чат |
| Admin | категории, пользователи (блокировка и проверка мастеров), заказы, отзывы, жалобы, журнал действий, статистика |

Регистрация доступна для ролей Client и Performer. Администратор создаётся автоматически при первом запуске.

### Подтверждение почты

После регистрации приходит письмо со ссылкой (действует 24 часа). Пока почта не подтверждена, можно смотреть каталог,
но нельзя оформлять заказы и заявки, публиковать услуги и портфолио, оставлять отзывы.
Услуги и страница мастера с неподтверждённой почтой скрыты. Без настроенного SMTP ссылка пишется в лог: `docker compose logs api`.

### Ступени мастера

| Ступень | Условие | Что доступно |
|---|---|---|
| Setup | чек-лист не пройден | настройка профиля; заказы, предложения, портфолио, расписание и ответы на отзывы закрыты |
| Limited | есть подтверждённая почта, профиль, услуга и документы | до 3 услуг, 5 работ в портфолио, 3 предложений в сутки |
| Verified | проверен администратором | услуги и предложения без ограничений, до 30 работ в портфолио |

Профиль заполнен, если указаны телефон, описание, специализация и город.

## Безопасность

- Пароли хранятся в виде хеша. После серии неверных паролей вход для email временно закрывается.
- Смена и сброс пароля завершают все прежние сессии (`TokenVersion`). При смене пароля ответ содержит новый токен.
  Уже открытое соединение чата живёт до истечения старого токена.
- Вход через Google в аккаунт с неподтверждённой почтой отменяет прежний пароль и сессии.
- Лимиты за 10 минут, у каждого действия свой счётчик (по IP): регистрация 10, вход 30, вход через Google 30,
  «забыли пароль» 5, сброс пароля 15, подтверждение почты 15, загрузка файлов 30. Повторное письмо с подтверждением (5)
  считается по вошедшему пользователю, а не по адресу.
  Настройки: `RateLimit:Enabled`, `RateLimit:{register|login|google|forgot-password|reset-password|confirm-email|resend-confirmation|upload}:PermitLimit` и `:WindowMinutes`.
- За обратным прокси задайте `Proxy:TrustedNetwork`, иначе лимиты будут общими для всех клиентов.
- Документы мастеров лежат в закрытой папке и отдаются только владельцу и администратору.

## API

Для защищённых методов нужен заголовок `Authorization: Bearer <token>`. В Swagger токен вставляется (без слова Bearer и без кавычек) через кнопку Authorize. Полный список методов и параметров смотри в Swagger.

| Группа | Адреса |
|---|---|
| Аутентификация | `POST /api/auth/register`, `login`, `google`, `forgot-password`, `reset-password`, `confirm-email`, `resend-confirmation`; `GET /api/auth/me` |
| Профиль | `GET/PUT /api/profile`, `PUT /api/profile/notifications`, `POST /api/profile/password`, `POST /api/profile/delete` |
| Категории | `GET/POST /api/categories`, `PUT/DELETE /api/categories/{id}` (изменение: Admin) |
| Каталог | `GET /api/catalog` (фильтры `location`, `lat`+`lng`, `radiusKm`; сортировка `Distance`), `GET /api/catalog/{id}`, `.../{id}/reviews`, `/api/catalog/locations` |
| Мастера | `GET /api/performers/{id}`, `.../portfolio`, `.../slots` |
| Корзина | `GET/DELETE /api/cart`, `POST /api/cart/items`, `PUT/DELETE /api/cart/items/{id}` |
| Заказы клиента | `POST /api/orders`, `POST /api/orders/quick`, `GET /api/orders/my`, `GET /api/orders/{id}`, `POST /api/orders/{id}/repeat`, `.../cancel` |
| Чат | `GET/POST /api/orders/{id}/messages`, `GET /api/orders/messages/unread`, `/hubs/chat` |
| Заявки на цену | `POST /api/requests`, `GET /api/requests/my`, `GET /api/requests/{id}`, `POST .../cancel`, `POST .../offers/{offerId}/accept` |
| Кабинет мастера | `GET /api/performer/onboarding`, `.../stats`, `.../orders`, `.../reviews`, `.../requests`; `PUT/DELETE /api/performer/requests/{id}/offer` |
| Услуги мастера | `GET/POST /api/performer/services`, `PUT .../{id}`, `PATCH .../{id}/hide`, `.../show` |
| Обработка заказов | `POST /api/orders/{id}/confirm`, `.../start`, `.../complete`, `.../reject` |
| Расписание и портфолио | `GET/PUT /api/performer/schedule`, `GET/POST /api/performer/portfolio`, `PUT/DELETE .../{id}`, `POST /api/uploads` |
| Проверка мастера | `GET /api/performer/verification`, `POST .../documents`, `DELETE .../documents/{id}` |
| Избранное | `GET /api/favorites`, `.../ids`, `POST/DELETE /api/favorites/services/{id}`, `.../performers/{id}` |
| Отзывы и жалобы | `POST /api/reviews`, `GET /api/reviews/my`, `POST/DELETE /api/performer/reviews/{id}/reply`, `POST /api/complaints` |
| Уведомления | `GET /api/notifications`, `.../unread-count`, `POST .../{id}/read`, `.../read-all` |
| Админ: пользователи | `GET /api/admin/users`, `POST .../{id}/block`, `unblock`, `verify`, `unverify`, `GET .../{id}/documents` |
| Админ: модерация | `GET /api/admin/reviews`, `POST .../{id}/hide`, `show`; `GET /api/admin/complaints`, `POST .../{id}/resolve`, `reject`; `GET /api/admin/categories`, `POST .../{id}/hide`, `show` |
| Админ: прочее | `GET /api/admin/orders`, `/api/admin/audit`, `/api/admin/stats`, `/api/admin/stats/orders-by-day` |

Заказ проходит статусы: `New` → `Confirmed` → `InProgress` → `Completed`; из `New` его можно отменить (`Cancelled`): клиент через `cancel`, исполнитель через `reject`. Каждый переход записывается в историю. Корзина при оформлении делится на отдельные заказы по исполнителям.

Каталог поддерживает поиск по названию, фильтры по категории (с вложенными), цене и минимальному рейтингу (`minRating`), сортировку (в том числе `RatingDesc`) и постраничный вывод.

Отзыв (оценка от 1 до 5 и текст) можно оставить только на позицию выполненного заказа, один отзыв на одну позицию. Средний рейтинг услуги и исполнителя считается по видимым отзывам; администратор может скрыть отзыв, и тогда он пропадает из списков и рейтинга.

Уведомления создаются автоматически. Исполнитель узнаёт о новом заказе, об отмене заказа клиентом и о новом отзыве, клиент узнаёт о смене статуса заказа. Прочитать можно только свои уведомления, обращение к чужому возвращает 404. Число непрочитанных (`unread-count`) удобно показывать у значка колокольчика.

Статистика для админки (`GET /api/admin/stats`) возвращает число клиентов, исполнителей и заблокированных пользователей, услуг (всего и активных), заказов (всего, по статусам и за последние 30 дней), сумму выполненных заказов, число отзывов (в том числе скрытых), среднюю оценку по видимым отзывам и пятёрку лучших исполнителей по сумме выполненных заказов.

Категорию нельзя удалить, если в ней есть подкатегории или услуги. Пользователь видит и меняет только свои данные: при обращении к чужому объекту API возвращает 404.

### Коды ответов

| Код | Значение |
|---|---|
| 400 | неверные данные запроса |
| 401 | нет токена, токен неверный или неверный логин/пароль |
| 403 | недостаточно прав или пользователь заблокирован |
| 404 | объект не найден |
| 409 | конфликт (email занят, недопустимый переход статуса заказа, повторный отзыв на ту же позицию) |
| 429 | слишком много запросов или попыток входа |

При 403 поле `code` может быть `email_not_confirmed` или `performer_setup_incomplete`.

## Структура репозитория

```
FixHub.Api/        приложение
  Common/          ошибки, фильтры, лимиты запросов
  Controllers/     контроллеры API
  Hubs/            чат (SignalR)
  Data/            AppDbContext
  DTOs/            объекты запросов и ответов
  Migrations/      миграции EF Core
  Models/          сущности и перечисления
  Services/        сервисы
  Program.cs       настройка приложения
FixHub.Tests/      unit и интеграционные тесты
db/seed.sql        тестовые данные
docs/              ER-диаграмма (fixhub - fixhub - public.png)
Dockerfile         образ API
docker-compose.yml API + PostgreSQL
```

## База данных

Сущности: User, Category (с вложенностью), Service, CartItem, Order, OrderItem, OrderStatusHistory, Review, Notification, PortfolioItem, FavoriteService, FavoritePerformer, а также сообщения чата, заявки и предложения цены, расписание, жалобы, документы мастеров и журнал действий. ER-диаграмма: docs/fixhub - fixhub - public.png.

- Денежные значения хранятся в типе numeric (decimal), время в UTC.
- Уникальный email пользователя; в корзине уникальная пара (клиент, услуга).
- Индексы по категории и цене услуг, по клиенту и статусу заказов.
- Ограничения: цена не меньше нуля, количество больше нуля, оценка отзыва от 1 до 5, один отзыв на позицию заказа (уникальный индекс). Для уведомлений есть индекс по паре (пользователь, прочитано).
- Роли и статусы хранятся в виде текста.

## Если не запускается

| Симптом | Что проверить |
|---|---|
| Контейнер `api` не `healthy` | `docker compose logs api --tail 100` |
| `port is already allocated` | заняты порты 5432 или 8080 |
| `localhost:8080` обрывает соединение, а `127.0.0.1:8080` работает | порт на IPv6 занят другим процессом: `netstat -ano \| findstr :8080` |

## Превью ссылок (Open Graph)

Фронтенд — SPA, а краулеры мессенджеров JavaScript не выполняют. Поэтому бэкенд отдаёт готовый HTML
с заголовком, описанием и картинкой: `GET /share/services/{id}` и `GET /share/performers/{id}`.
Людей эти адреса сразу перенаправляют на сайт (адрес берётся из `App:BaseUrl`). Фронтенд подставляет
такие ссылки в кнопку «Поделиться». Чтобы превью работало и для обычных ссылок вида `/services/5`,
настройте на веб-сервере отдачу `/share/...` для ботов (пример в README фронтенда).
