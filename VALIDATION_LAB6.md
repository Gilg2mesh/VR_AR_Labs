# Протокол перевірки ЛР6.2

Статус: **61/61 перевірка пройшла** для двох фактичних Unity Editor Play-сеансів із Meta XR Simulator. Native Save та Restore завершилися успішно; фізичний VR-шолом не перевірявся.

Джерело вимог: методичні вказівки, варіант 6.2 «Змішана реальність», сторінки 4–5; у робочому витягу `labs.txt` це рядки 141–156. Рядки 139–140 завершують вимоги варіанта 6.1.

## Матриця приймання

| Вимога | Критерій | Доказ, який потрібно зберегти | Стан |
| --- | --- | --- | --- |
| Passthrough | Прозорий alpha камери та активний шар показують кімнату симулятора. | `passthroughInitialized/Supported/ExtensionEnabled=true`, події Resumes 1 і 2, фактичний кадр Meta. | Підтверджено в Editor |
| Семантичні площини | Кімната отримана через MRUK LoadSceneFromDevice. | 1 Floor, 8 Wall, 1 Table; 27 runtime-якорів; 0 invalid handles; UUID та мітки в `sceneAnchors`. | Підтверджено в Editor |
| Об’єкт на столі | Mainboard + RAM на runtime TABLE. | `objectPlaced=true`; TABLE UUID наведено нижче; `surfaceGapMeters=0.0020000154618173838`. | Підтверджено в Editor |
| Просторовий якір | Створений, локалізований і відстежуваний OVRSpatialAnchor. | `anchorCreated=true`, `anchorLocalized=true`, `anchorTracked=true` в обох сеансах. | Підтверджено в Editor |
| Локальне збереження | Успішний native Save та відповідний локальний UUID-запис. | Перший сеанс: `anchorState=Saved`, `saves=1`; UUID збігається з `uuid.json`. | Підтверджено в Editor |
| Відновлення після Play restart | Інший runId; native Load/Localize того самого UUID. | Другий сеанс: `anchorState=Restored`, `restored=true`, `loads=1`, `saves=0`; похибка 0 м / 0,00000170755°. | Підтверджено в Editor |
| Unity Editor + Meta | Два окремі сеанси Play Mode із синтетичною кімнатою. | `editor=true`, `xrReady=true`, tracking голови та обох контролерів; Meta runtime source. | Підтверджено |

## Фактичні дані

Середовище: Unity 6000.7.1f1; Meta XR Core SDK 210.0.0 і MR Utility Kit 210.0.0; Meta XR Simulator 207.1, кімната Bedroom.

| Показник | Save | Restore |
| --- | --- | --- |
| Час спостереження, UTC | 2026-12-19 16:16:25.3910254 | 2026-12-19 16:21:46.5020301 |
| runId | `995e2adc-a7bc-4cee-abaf-e6fac76f61ef` | `c1d884c2-f7a7-48e0-b5ef-743bdcc3aa6d` |
| UUID якоря | `ad9a350a-ea4e-c54f-b9a6-9a08e23d3e7e` | той самий |
| UUID стола | `f87bd060-5cad-4586-9e0b-6e18c611340d` | той самий |
| Збереження / відновлення | 1 / 0 | 0 / 1 |
| Anchor Tracked | true | true |

Джерела: [Save](Evidence/Lab6/meta/save.json), [Restore](Evidence/Lab6/meta/restore.json), [UUID-запис](Evidence/Lab6/meta/uuid.json), [підсумок 61/61](Evidence/Lab6/persistence-results.json). UUID записано після успішного native Save о 16:16:15.4627624 UTC. Робоче сховище: `Application.persistentDataPath/Lab6/anchor.json`.

Фактичні оглядові кадри відповідних сеансів: [після Save](Evidence/Lab6/meta/save-ui.jpg) і [після Restore](Evidence/Lab6/meta/restore-ui.jpg). Вони показують кімнату та панель здалеку; це не крупний план цифрової моделі.

Збереження запущено кнопкою через інтерфейс Meta. Editor helper лише відкрив сцену/Play і завершив процес після підтвердженого стану; він не викликав Save замість UI. У другому сеансі відновлення відбулося автоматично за збереженим UUID. Перевірка `Tools/Lab6/verify_persistence.py` зіставила фактичні спостереження; вона не замінює виклики Meta API та не перевіряє фізичне обладнання.

Допуски перевірки: відстань над поверхнею 0,002 ± 0,005 м; відновлення відносно того самого стола — не більше 0,02 м та 2°. Фактична похибка: 0 м та 1,7075472925031877 × 10⁻⁶°. UUID й API-стани перевіряються окремо від пози.

## Межі доказів

| Джерело перевірки | Що воно підтверджує | Чого саме по собі не підтверджує |
| --- | --- | --- |
| Статичний огляд коду/сцени | Налаштування камери, використані API, обробку станів, місце збереження. | Фактичний passthrough, семантику runtime, успішний Spatial Anchor. |
| Програмний автотест із підставленою кімнатою чи anchor provider | Логіку вибору стола, UI, обробку помилок та серіалізацію. | Meta Scene API або runtime Spatial Anchors. |
| Meta XR Simulator у Unity Editor | Отримання синтетичної кімнати та runtime MR/anchor-операції, якщо зафіксовано відповідні API-результати. | Роботу фізичного шолома чи сканування реальної кімнати. |
| JSON із координатами | Запис і читання даних застосунку. | Збереження runtime Spatial Anchor без UUID і результатів Save/Load/Localize. |
| Один кадр після повторного запуску | Вигляд сцени у цей момент. | Завантаження попереднього якоря без пов’язаних даних двох сеансів. |

## Сценарій перевірки в Meta

Сцена: `Assets/Lab6/Scenes/Lab6_MixedReality.unity`; меню **VR Labs → Lab 6 → Open Mixed Reality**; launcher `Open_Lab6_Simulator.cmd`; метод відкриття `VRLabs.Editor.Lab6WorkshopBuilder.OpenScene`. Заплановані файли пакета: `outputs/Open_Lab6.cmd`, `outputs/Run_Lab6.cmd`, `outputs/Windows_Lab6/VR_AR_Lab6.exe`. Наявність точки входу в коді не є результатом перевірки її запуску.

1. Відкрити зазначену MR-сцену в Unity Editor з Meta XR Simulator. Зафіксувати обрану кімнату та resolved-версії пакетів.
2. Запустити Play Mode. Дочекатися завершення завантаження кімнати; записати джерело, Floor/Wall/Table та їхні ідентифікатори.
3. Перевірити passthrough і автоматичне розміщення моделі Mainboard + RAM на семантичному TABLE. Зафіксувати кадр і геометрію. Якщо потрібно повторно запросити кімнату, натиснути «Оновити кімнату».
4. На панелі «Майстерня у вашій кімнаті» натиснути «Зберегти панель». Дочекатися Created/Localized та успішного Save; зберегти UUID і локальний запис. Trigger натискає кнопку; F1/A/Menu повертає панель перед користувачем.
5. Зупинити Play Mode. Не очищати локальне сховище та не змінювати кімнату між цими двома сеансами.
6. Запустити Play Mode вдруге. Перевірити автоматичний запит збереженого UUID; зафіксувати Load/Localize того самого UUID, відновлене вікно, його pose та похибку до натискання F1/A/Menu. Кнопка «Відновити» дозволяє окремо повторити запит. Не натискати «Видалити якір» між цими сеансами. Окремо вказати, якщо runtime не підтримав операцію.

## Межі підтвердженого результату

Фінальний BuildAll із основного репозиторію завершився кодом 0. Окремий Windows Player (`editor=false`, runId `22f57e1d-988e-46c2-9f75-a45fb1f50dc1`) о 16:29:58.8309126 UTC відновив UUID `ad9a350a-ea4e-c54f-b9a6-9a08e23d3e7e`: `loads=1`, `saves=0`, `anchorTracked=true`, 1 Floor/8 Wall/1 Table, модель розміщена з проміжком близько 2 мм. Порівняння з першим Editor Save — 61/61. Докази: [Player](Evidence/Lab6/meta/player.json), [перевірка Player](Evidence/Lab6/player-persistence-results.json), [походження та hashes збірки](Evidence/Lab6/player-build-provenance.json).

61 перевірка означає перевірку узгодженості фактичних runtime-спостережень, а не 61 окремий запуск Meta. Editor- і Player-порівняння використовують один початковий Save, тому їх не слід трактувати як 122 незалежні сценарії. Кімната синтетична, її семантика отримана з runtime; фізичний шолом і сканування реальної кімнати не перевірялися.

Напис «XR Simulator runtime disabled» у Meta відображає глобальний override. Launcher передає `XR_RUNTIME_JSON` новим процесам; підтверджені Editor-сеанси працювали саме з цим налаштуванням і активним Meta runtime.
