# Подключение к API

На Mac запустите Docker Desktop, клонируйте репозиторий и выберите ветку feature/minio-storage.

```sh
git fetch origin
git switch feature/minio-storage
docker compose up -d --build
docker compose run --rm seed
```

API доступен на http://127.0.0.1:5180. Полный контракт действующих ручек есть в [openapi.json](openapi.json) и на /openapi/v1.json запущенного сервера. Импортируйте JSON в Postman. Готовые сценарии есть в [коллекции лендингов](examples/cover-workflow.postman_collection.json) и [коллекции загрузки](examples/media.postman_collection.json).

В [коллекции калькулятора](examples/calculator.postman_collection.json) выполните 54 и 55 для создания и публикации тестовой страницы. Затем меняйте `quantity` в Body запроса 57 от 4 до 48 с шагом 4. При 16 занятиях ожидается скидка 10% и итог 20 160 ₽. Запросы 58–65 проверяют скидки, подмену цены, ошибки ввода, доступ участника и ID со слешем.

Полный путь от создания до удаления проходит [коллекция calculator-workflow](examples/calculator-workflow.postman_collection.json), запросы 66–87. Она проверяет расчёт в редакторе и у посетителя, смену цены в черновике и повторную публикацию. Каждый запуск создаёт и удаляет свою страницу, поэтому её можно запускать подряд без ручной замены ID. Запуск через Newman описан в README.

- Для редактора используйте Authorization с Bearer local-a или Bearer local-b. Публичный GET без токена показывает гостевой вариант, с Bearer local-member — вариант участника.
- POST лендинга принимает slug и content, PUT принимает revision и content. Передавайте [JSON редактора](examples/frontend-event-cover-export.json) целиком в content. Для каждой правки берите revision из последнего ответа. При 409 перечитайте черновик.
- Для предпросмотра используйте GET /api/landings/{id}/preview. Публикация через POST /api/landings/{id}/publish принимает revision. После публикации рендерер читает GET /api/public/landings/{slug}.
- Для блока `calculator` на опубликованной странице используйте POST /api/public/landings/{slug}/blocks/{blockId}/calculate с телом `{ "quantity": 16 }`. Ответ содержит `quantity`, `subtotal`, `discountPct`, `total`, `pricePerLesson` и `currency`. Цена и скидки берутся из публикации, поэтому передавать их не нужно. `blockId` — поле `id` блока из публичного JSON. Перед подстановкой в URL примените `encodeURIComponent(block.id)` один раз. Например, `calc/day` передаётся как `calc%2Fday`, а `calc%2Fday` как `calc%252Fday`. 404 означает, что блока нет для этого посетителя, 400 с ключом `quantity` — что количество не подходит под диапазон и шаг.
- Для цены в редакторе до публикации используйте POST /api/landings/{id}/blocks/{blockId}/calculate с токеном владельца и тем же телом `{ "quantity": 16 }`. Расчёт идёт по сохранённому черновику, а не по публикации, поэтому сумма может отличаться от той, что видит посетитель. Параметр `segment` (`guest` по умолчанию или `member`) выбирает, какие блоки доступны, как в preview. `blockId` кодируется так же, как в публичном маршруте. Ничего не сохраняется и ревизии не меняются.
- Загрузка через POST /api/media/images принимает multipart/form-data с одним полем file. Ответ 201 содержит ID. Выдача изображения по ID, удаление и привязка изображения к лендингу ещё в работе.
- При запуске интерфейса на другом origin потребуется прокси фронтенда на /api или настройка CORS. Тестовые токены и сервисы Compose предназначены для локальной работы.
