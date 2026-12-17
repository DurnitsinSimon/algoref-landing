# Подключение к API

На Mac запустите Docker Desktop, клонируйте репозиторий и выберите ветку feature/minio-storage.

```sh
git fetch origin
git switch feature/minio-storage
docker compose up -d --build
docker compose run --rm seed
```

API доступен на http://127.0.0.1:5180. Полный контракт действующих ручек есть в [openapi.json](openapi.json) и на /openapi/v1.json запущенного сервера. Импортируйте JSON в Postman. Готовые сценарии есть в [коллекции лендингов](examples/cover-workflow.postman_collection.json) и [коллекции загрузки](examples/media.postman_collection.json).

- Для редактора используйте Authorization с Bearer local-a или Bearer local-b. Публичный GET без токена показывает гостевой вариант, с Bearer local-member — вариант участника.
- POST лендинга принимает slug и content, PUT принимает revision и content. Передавайте [JSON редактора](examples/frontend-event-cover-export.json) целиком в content. Для каждой правки берите revision из последнего ответа. При 409 перечитайте черновик.
- Для предпросмотра используйте GET /api/landings/{id}/preview. Публикация через POST /api/landings/{id}/publish принимает revision. После публикации рендерер читает GET /api/public/landings/{slug}.
- Загрузка через POST /api/media/images принимает multipart/form-data с одним полем file. Ответ 201 содержит ID. Выдача изображения по ID, удаление и привязка изображения к лендингу ещё в работе.
- При запуске интерфейса на другом origin потребуется прокси фронтенда на /api или настройка CORS. Тестовые токены и сервисы Compose предназначены для локальной работы.
