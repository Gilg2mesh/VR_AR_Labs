# ЛР5 — стан перевірки

Стан на **19.12.2026**: сервер пройшов **10/10 тестів**, автоматичні сценарії у Unity Editor та Windows Player — **по 31/31**, помилок немає. Фінальна збірка Windows успішна. Окремий **Editor Play Mode-сеанс через інтерфейс Meta** завершив майстер і POST із відповідною серверною квитанцією. Автотести використовують програмні uGUI callbacks; Meta-сеанс — фактичні VR-ray події від інтерфейсу симулятора. HTTP-запити справжні в обох випадках.

| Вимога | Критерій приймання | Потрібний доказ | Поточний стан |
|---|---|---|---|
| Локальний HTTP-сервер | GET датчиків, POST, валідація й повтори | [server-test-results.json](Evidence/Lab5/server-test-results.json) | **10/10 пройдено**; Unity/Meta не входили до запуску |
| Фінальна збірка Windows | BuildPipeline і успішний вихід Unity | Локальний `work/lab5/build-2.log`: `LAB5_BUILD_READY`, код 0 | Успішна |
| Автотест фінального Windows Player | Той самий HTTP-сценарій після збірки | [player-http-results.json](Evidence/Lab5/player-http-results.json) | **31/31 пройдено**, `editor: false`, `realHttp: true`, без Meta |
| Модуль C# на UnityWebRequest | GET і POST виконуються клієнтом Unity через HTTP | [Editor results](Evidence/Lab5/editor-http-results.json), `editor: true`, `realHttp: true` | Пройдено автотестом |
| Динамічний JSON | Повторний GET отримує новий номер/час вибірки; JSON розбирається в модель | Перевірка `A second GET receives a new dynamic measurement` | Пройдено автотестом |
| Просторовий UI | Дані й одиниці показані на World-Space Canvas у VR-сцені | [Дашборд](Evidence/Lab5/screens/01-dashboard.png), перевірки Canvas і текстів | Пройдено автотестом |
| POST після майстра ЛР3 | Пакет відповідає завершеній спробі; незавершена/невалідна форма не надсилається | [Квитанція](Evidence/Lab5/screens/04-post-confirmed.png), [серверний JSONL](Evidence/Lab5/editor-server-sessions.jsonl) | Пройдено автотестом; три окремі спроби |
| Завантаження й успіх | UI показує Loading під час очікування та Success після валідної відповіді | [Loading](Evidence/Lab5/screens/02-loading.png), стани результату | Пройдено автотестом |
| Помилки та відновлення | Некоректний JSON, 503, timeout і connection refusal дають Error; повтор відновлює Success | [HTTP 503](Evidence/Lab5/screens/03-error.png), перевірки results | Пройдено автотестом |
| Unity Editor + емулятор | Реальні запити з Editor Play Mode, результат видно в Meta | [editor-http.json](Evidence/Lab5/meta/editor-http.json), [UI](Evidence/Lab5/meta/ui-observation.json), [кадр](Evidence/Lab5/meta/post-confirmed.jpg), [сервер](Evidence/Lab5/meta/server-session.jsonl) | Підтверджено: 14 ray-натискань, майстер завершено, POST прийнято |

## Підтверджені серверні тести

[Результат фінального запуску](Evidence/Lab5/server-test-results.json), UTC **2026-12-19T15:05:55.012Z**: `passed: true`, `tests: 10`, `failures: 0`, `errors: 0`, тривалість близько **6 с**. Перевірено:

1. Приймання нового POST, тотожний повтор із тією самою квитанцією та конфлікт іншого payload з тим самим `sessionId`.
2. Збереження пошкодженого сховища без перезапису та відмова читати некоректний запис.
3. Тестові негативні маршрути й невідомий endpoint.
4. `/health` і динамічні показники `/api/sensors`.
5. Некоректний JSON/UTF-8, дублікати полів і завеликий body.
6. Типи, допустимі діапазони та точний набір полів POST.
7. Збереження receipt після перезапуску сервера.
8. Один запис для одночасних тотожних повторів.
9. Валідний JSON після затримки на повільному маршруті.
10. Timeout клієнта на повільному маршруті без порушення `/health`.

Ці результати підтверджують серверний контракт. Вони не доводять показ його відповідей у World-Space Canvas чи надсилання результату після фактичного проходження майстра в Unity.

## Автотест у Unity Editor: 31/31

[editor-http-results.json](Evidence/Lab5/editor-http-results.json) містить `passed: true`, `editor: true`, `realHttp: true`, 31 `checks` і порожній `errors`. `metaRuntimeValidated: false`, OpenXR і трекінг вимкнені. Ввід — **programmatic uGUI pointer events та InputField callbacks**; HTTP-відповіді не підмінялися. Це автоматичний Editor-сценарій, а не керування через Meta.

Перевірено динамічний GET і World-Space UI; Loading, відсутність дубльованого паралельного GET, некоректний JSON, HTTP 503, timeout, connection refusal, збереження останніх коректних показників і відновлення. Майстер не надсилає незавершену або невалідну спробу; завершення запускає POST і повертає дашборд із квитанцією. Підтверджено захист від повторних повідомлень стану, серверну дедуплікацію, чергу двох різних спроб, ручний повтор, скасування запиту при вимкненні клієнта й подальше відновлення.

Підсумкові лічильники: **9 GET-спроб / 4 успіхи**, **4 POST-спроби / 3 успіхи**, черга порожня. UI-діагностика записала 23 `mouseClicks` від програмних uGUI-подій та 0 `rayClicks`; їх не слід подавати як фізичні кліки користувача або Meta-ray.

### Відповідність кадрів і сеансів

Чотири кадри — [дашборд](Evidence/Lab5/screens/01-dashboard.png), [Loading](Evidence/Lab5/screens/02-loading.png), [помилка](Evidence/Lab5/screens/03-error.png) і [POST](Evidence/Lab5/screens/04-post-confirmed.png) — належать до автоматичного Editor-сценарію з реальною мережею. Кадр POST показує **першу** спробу `HTTP Fixture`: 32 ГБ, 1 помилка, `sessionId: bafea3c2-523d-4b76-a7c1-336abd7a8527`, `receiptId: c6f64af4-29a8-4c7c-b21c-e5363d3b582b`.

Фінальний блок JSON належить пізнішій спробі **Queued Two**: `sessionId: 184dc18c-71c9-468a-adbb-5cce19cea958`, `receiptId: 43e6be15-16f0-48c6-b9f6-1005d9538918`, 32 ГБ, 0 помилок. [Серверний JSONL](Evidence/Lab5/editor-server-sessions.jsonl) містить обидві відповідні пари та проміжну `Queued One`. Ідентифікатори першого кадру й фінального JSON не змішуються. Малі тривалості близько 0,03–0,04 с відповідають автоматичному проходженню, а не часу людини.

## Фінальний Windows Player: 31/31

[Player-результат](Evidence/Lab5/player-http-results.json) містить 31 успішну перевірку, порожній `errors`, `editor: false`, `realHttp: true`, `metaRuntimeValidated: false`. Фінальний стан має 9 GET-спроб / 4 успіхи, 4 POST-спроби / 3 успіхи та порожню чергу. Це окремий запуск з іншими sessionId; він не підміняє Editor-кадри вище.

Його фінальна `Queued Two` має `sessionId: 8dd6827b-07bc-4495-b2be-4acfdd9c9f80`, `receiptId: ae325d4f-4d48-466d-97e2-6c1c004edf60`. Відповідний запис є в [об'єднаному серверному JSONL Editor і Player](Evidence/Lab5/player-and-editor-server-sessions.jsonl). Докази фактичного Meta-вводу до цих двох автотестів не входять.

## Проходження через інтерфейс Meta у Unity Editor

[Мережеве спостереження](Evidence/Lab5/meta/editor-http.json) та [UI-діагностика](Evidence/Lab5/meta/ui-observation.json), UTC **2026-12-19T15:12:10.4465918Z**, підтверджують `editor: true`, `automatedUi: false`, активний OpenXR і трекінг голови та обох контролерів. Сеанс виконано через інтерфейс Meta з автоматизацією миші; програмний self-test вимкнено. Unity отримала **14 rayClicks, 0 mouseClicks, 0 pokeClicks**. Це не заява про ручне проходження користувачем або фізичний шолом.

GET: **22 спроби / 22 успіхи**, у знімку показники вибірки №28 з часовою міткою `2026-12-19T15:12:00.623Z`. POST: **1 спроба / 1 успіх**, черга 0. UI зафіксував 6 натискань екранної клавіатури, 2 зміни toggles, 2 відповіді та 1 завершення майстра; slider не змінювався, обрано початкові 16 ГБ.

Підсумок — **C C / 16 ГБ / 304,1068281 с / 0 помилок**, `passed: true`. `sessionId: f823530f-2edf-4e95-98be-d17728389e83`, `receiptId: 652bc5f6-9dca-4b2b-9d5c-0199052fd9a8`. [Фактичний серверний запис](Evidence/Lab5/meta/server-session.jsonl) містить той самий payload і receipt; сервер отримав його о **15:11:48.673 UTC**. [Кадр Meta](Evidence/Lab5/meta/post-confirmed.jpg) показує дашборд із підтвердженням відправлення.

Негативні мережеві випадки, черга й повтори підтверджені автотестами; вони не видаються за дії цього Meta-сеансу. Його sessionId відокремлено від трьох Editor-спроб і трьох Player-спроб.

## Перевірено за поточним кодом

Сцена — `Assets/Lab5/Scenes/Lab5_NetworkWorkshop.unity`. [Open_Lab5_Simulator.cmd](Open_Lab5_Simulator.cmd) викликає [Start_Server.ps1](Server/Lab5/Start_Server.ps1) і відкриває сцену через `VRLabs.Editor.Lab5WorkshopBuilder.OpenScene`.

`Lab5Dashboard` створює World-Space Canvas, автоматично відкриває дашборд після старту й надає **«Оновити показники»**, **«Повторити відправлення»**, **«Відкрити майстер →»**. У формі є **«Датчики»**; після нового завершення майстра відбувається повернення до дашборду з відповідним receipt. `Lab5NetworkClient` підписаний на стан майстра, використовує UnityWebRequest для `/api/sensors` та `/api/sessions`, зберігає непідтверджені пакети в черзі поточного сеансу.

Для фактичної перевірки Meta потрібні **Controller для обох рук**, **Point & click ON**, **Compatibility mode ON**, **ISDK pointer offset OFF**. Налаштування Hand із ЛР4 не є потрібним режимом цього сценарію.

## Межі доказів

Локальний HTTP mock-сервер прямо дозволений методичкою. Його синтетичні показники датчиків не є доказом вимірювань фізичного обладнання, але не скасовують факту справжнього HTTP-обміну через UnityWebRequest.

Джерело даних і спосіб UI-вводу розглядаються окремо. Програмний UI-сценарій може перевірити справжній HTTP, але його не слід називати проходженням через інтерфейс Meta. Відкрите вікно Meta саме по собі не доводить, що запити виконувалися саме з Unity Editor.

Успішна локальна валідація майстра не дорівнює успішному POST. Потрібно зіставити фінальний клієнтський JSON, HTTP-відповідь і серверний запис за `sessionId`. Завантаження датчиків не замінює перевірку відправлення результату.

Перевірки ЛР1–ЛР4 не успадковують новий статус від тестів ЛР5. Фізичний VR-шолом і реальні датчики поки не перевірялися.
