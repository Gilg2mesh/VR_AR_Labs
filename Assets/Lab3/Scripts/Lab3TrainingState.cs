using System;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace VRLabs
{
    public enum Lab3Stage { Preparation, Configuration, Quiz, Result }

    [Serializable]
    public sealed class Lab3Counters
    {
        public int nameEdits, toggleChanges, sliderChanges, answerChanges, keyboardPresses;
        public int nextClicks, backClicks, restarts, saveClicks, resetClicks;
        public int validationFailures, completions;
    }

    [Serializable]
    public sealed class Lab3Result
    {
        public string id;
        public string startedUtc;
        public string completedUtc;
        public double durationSeconds;
        public int errors;
        public string participantName;
        public int ramCapacityGb;
        public int[] quizAnswers;
        public bool passed;
    }

    [DisallowMultipleComponent]
    public sealed class Lab3TrainingState : MonoBehaviour
    {
        const string FormKind = "VRLabs.Lab3.Form";
        static readonly int[] Capacities = { 8, 16, 32, 64 };
        readonly int[] answers = { -1, -1 };
        string storageOverride;
        bool sessionStarted;
        long startTicks;
        DateTime startedUtc;
        double completedDuration;

        [Serializable]
        sealed class FormData
        {
            public string kind;
            public int version;
            public string participantName;
            public bool esdConfirmed;
            public bool powerOffConfirmed;
            public int ramIndex;
        }

        public Lab3Stage Stage { get; private set; } = Lab3Stage.Preparation;
        public string ParticipantName { get; private set; } = "";
        public bool EsdConfirmed { get; private set; }
        public bool PowerOffConfirmed { get; private set; }
        public int RamIndex { get; private set; } = 1;
        public int RamCapacityGb => RamIndex >= 0 && RamIndex < Capacities.Length ? Capacities[RamIndex] : 0;
        public int[] QuizAnswers => (int[])answers.Clone();
        public string Status { get; private set; } = "Введіть ім’я та підтвердьте підготовку до роботи.";
        public int ValidationErrors { get; private set; }
        public double ElapsedSeconds => !sessionStarted ? 0 : Stage == Lab3Stage.Result
            ? completedDuration : Math.Max(0, (Stopwatch.GetTimestamp() - startTicks) / (double)Stopwatch.Frequency);
        public Lab3Result LastResult { get; private set; }
        public Lab3Counters Counters { get; } = new Lab3Counters();
        public string FormPath => Path.Combine(StorageDirectory, "form.json");
        public string ResultPath => Path.Combine(StorageDirectory, "result.json");
        string StorageDirectory => storageOverride ?? Path.Combine(Application.persistentDataPath, "Lab3");
        public event Action Changed;

        public void BeginSession()
        {
            if (sessionStarted || Stage == Lab3Stage.Result)
                return;
            StartSession();
            Notify();
        }

        void StartSession()
        {
            if (sessionStarted)
                return;
            sessionStarted = true;
            startTicks = Stopwatch.GetTimestamp();
            startedUtc = DateTime.UtcNow;
        }

        public void SetParticipantName(string value)
        {
            value = value ?? "";
            if (ParticipantName == value)
                return;
            ParticipantName = value;
            ++Counters.nameEdits;
            Notify();
        }

        public void SetEsd(bool value)
        {
            if (EsdConfirmed == value)
                return;
            EsdConfirmed = value;
            ++Counters.toggleChanges;
            Notify();
        }

        public void SetPowerOff(bool value)
        {
            if (PowerOffConfirmed == value)
                return;
            PowerOffConfirmed = value;
            ++Counters.toggleChanges;
            Notify();
        }

        public void SetRamIndex(int value)
        {
            if (RamIndex == value)
                return;
            RamIndex = value;
            ++Counters.sliderChanges;
            Notify();
        }

        public void SetAnswer(int question, int answer)
        {
            if (question < 0 || question >= answers.Length || answer < -1 || answer > 2)
            {
                Invalid("Оберіть відповідь 1–3 для одного з двох запитань.");
                return;
            }
            if (answers[question] == answer)
                return;
            answers[question] = answer;
            ++Counters.answerChanges;
            Notify();
        }

        public void RecordKeyboardPress()
        {
            ++Counters.keyboardPresses;
            Notify();
        }

        public bool Next()
        {
            ++Counters.nextClicks;
            if (Stage == Lab3Stage.Result)
            {
                Status = "Результат уже збережено. Для нового проходження натисніть «Пройти ще раз».";
                Notify();
                return false;
            }
            StartSession();
            switch (Stage)
            {
                case Lab3Stage.Preparation:
                    string name = ParticipantName.Trim();
                    if (name.Length < 2 || name.Length > 40)
                        return Invalid("Введіть ім’я від 2 до 40 символів без пробілів на початку й у кінці.");
                    if (!EsdConfirmed || !PowerOffConfirmed)
                        return Invalid("Підтвердьте захист від статичної електрики та вимкнення живлення обома перемикачами.");
                    ParticipantName = name;
                    Stage = Lab3Stage.Configuration;
                    Status = "Оберіть місткість оперативної пам’яті повзунком.";
                    break;
                case Lab3Stage.Configuration:
                    if (RamCapacityGb == 0)
                        return Invalid("Оберіть одну з місткостей RAM: 8, 16, 32 або 64 ГБ.");
                    Stage = Lab3Stage.Quiz;
                    Status = "Дайте відповіді на обидва запитання та натисніть «Перевірити».";
                    break;
                case Lab3Stage.Quiz:
                    if (answers[0] < 0 || answers[1] < 0)
                        return Invalid("Оберіть відповідь у кожному з двох запитань.");
                    if (answers[0] != 1)
                        return Invalid("Перевірте відповідь на запитання 1: сумістіть ключ RAM із пазом слота, не застосовуйте надмірного зусилля.");
                    if (answers[1] != 2)
                        return Invalid("Перевірте відповідь на запитання 2: перед роботою всередині ПК вимкніть живлення.");
                    return Complete();
            }
            Notify();
            return true;
        }

        public void Back()
        {
            ++Counters.backClicks;
            if (Stage == Lab3Stage.Configuration)
            {
                Stage = Lab3Stage.Preparation;
                Status = "Перевірте ім’я та обидва підтвердження підготовки.";
            }
            else if (Stage == Lab3Stage.Quiz)
            {
                Stage = Lab3Stage.Configuration;
                Status = "Перевірте вибрану місткість RAM.";
            }
            else
                Status = Stage == Lab3Stage.Result
                    ? "Збережений результат не змінюється. Для нового проходження натисніть «Пройти ще раз»."
                    : "Це перший крок майстра.";
            Notify();
        }

        public void RestartWizard()
        {
            ++Counters.restarts;
            ResetWizardState();
            Status = "Нове проходження: перевірте збережені у формі дані підготовки.";
            Notify();
        }

        void ResetWizardState()
        {
            Stage = Lab3Stage.Preparation;
            answers[0] = answers[1] = -1;
            ValidationErrors = 0;
            sessionStarted = false;
            startTicks = 0;
            startedUtc = default;
            completedDuration = 0;
        }

        public bool SaveForm()
        {
            ++Counters.saveClicks;
            if (!StorageReady())
                return false;
            if (RamCapacityGb == 0)
                return Invalid("Перед збереженням оберіть місткість RAM: 8, 16, 32 або 64 ГБ.");
            var form = new FormData
            {
                kind = FormKind, version = 1, participantName = ParticipantName,
                esdConfirmed = EsdConfirmed, powerOffConfirmed = PowerOffConfirmed, ramIndex = RamIndex
            };
            try
            {
                WriteJson(FormPath, JsonUtility.ToJson(form, true));
                Status = "Форму збережено. Відповіді тесту та поточний крок не входять до чернетки.";
                Notify();
                return true;
            }
            catch (Exception exception) when (IsStorageError(exception))
            {
                return StorageFailure("Не вдалося зберегти форму", exception);
            }
        }

        public bool LoadForm()
        {
            if (!StorageReady())
                return false;
            try
            {
                if (!File.Exists(FormPath))
                {
                    Status = "Збереженої форми ще немає. Заповніть дані підготовки.";
                    Notify();
                    return false;
                }
                if (new FileInfo(FormPath).Length > 1024 * 1024)
                    throw new InvalidDataException("Файл форми має неприпустимий розмір.");
                FormData form = JsonUtility.FromJson<FormData>(File.ReadAllText(FormPath, Encoding.UTF8));
                if (form == null || form.kind != FormKind || form.version != 1 || form.participantName == null ||
                    form.ramIndex < 0 || form.ramIndex >= Capacities.Length)
                    throw new InvalidDataException("Формат збереженої форми не підтримується.");
                ParticipantName = form.participantName;
                EsdConfirmed = form.esdConfirmed;
                PowerOffConfirmed = form.powerOffConfirmed;
                RamIndex = form.ramIndex;
                ResetWizardState();
                Status = "Форму завантажено. Перевірте дані та розпочніть нове проходження.";
                Notify();
                return true;
            }
            catch (Exception exception) when (IsStorageError(exception))
            {
                return StorageFailure("Не вдалося завантажити форму; поточні дані збережено", exception);
            }
        }

        public void ResetForm()
        {
            ++Counters.resetClicks;
            if (!StorageReady())
                return;
            try
            {
                // Delete exactly the saved draft; keep the directory and the completed result.
                if (File.Exists(FormPath))
                    File.Delete(FormPath);
                ParticipantName = "";
                EsdConfirmed = PowerOffConfirmed = false;
                RamIndex = 1;
                ResetWizardState();
                Status = "Форму скинуто. Раніше збережений результат залишено без змін.";
                Notify();
            }
            catch (Exception exception) when (IsStorageError(exception))
            {
                StorageFailure("Не вдалося скинути збережену форму; поточні дані збережено", exception);
            }
        }

        bool Complete()
        {
            if (!StorageReady())
                return false;
            // Revalidate fields in case another input changed them while the quiz was open.
            if (ParticipantName.Trim().Length < 2 || ParticipantName.Trim().Length > 40 ||
                !EsdConfirmed || !PowerOffConfirmed || RamCapacityGb == 0)
                return Invalid("Дані підготовки або RAM змінилися. Натисніть «Назад» і перевірте попередні кроки.");
            var result = new Lab3Result
            {
                id = Guid.NewGuid().ToString("D"),
                startedUtc = startedUtc.ToString("O", CultureInfo.InvariantCulture),
                completedUtc = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture),
                durationSeconds = ElapsedSeconds,
                errors = ValidationErrors,
                participantName = ParticipantName.Trim(),
                ramCapacityGb = RamCapacityGb,
                quizAnswers = (int[])answers.Clone(),
                passed = true
            };
            try
            {
                WriteJson(ResultPath, JsonUtility.ToJson(result, true));
            }
            catch (Exception exception) when (IsStorageError(exception))
            {
                return StorageFailure("Відповіді правильні, але результат не збережено. Перевірте доступ до папки та натисніть «Перевірити»", exception);
            }
            LastResult = result;
            completedDuration = result.durationSeconds;
            Stage = Lab3Stage.Result;
            ++Counters.completions;
            Status = "Навчання завершено успішно. Результат збережено у result.json.";
            Notify();
            return true;
        }

        public void SetStorageDirectoryForTests(string absolutePath)
        {
            bool selfTest = Array.Exists(Environment.GetCommandLineArgs(), argument => argument == "--lab3-self-test");
            if (!selfTest)
                throw new InvalidOperationException("Test storage requires --lab3-self-test.");
            if (string.IsNullOrWhiteSpace(absolutePath) || !Path.IsPathFullyQualified(absolutePath))
                throw new ArgumentException("Test storage must be an absolute path.", nameof(absolutePath));
            string fullPath = Path.GetFullPath(absolutePath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string root = Path.GetPathRoot(fullPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (string.Equals(fullPath, root, StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("A filesystem root cannot be test storage.", nameof(absolutePath));
            string[] segments = fullPath.Split(new[] { '/', '\\' }, StringSplitOptions.RemoveEmptyEntries);
            bool marked = Array.Exists(segments, segment => segment.Equals("Lab3Tests", StringComparison.OrdinalIgnoreCase) ||
                segment.StartsWith("Lab3Tests-", StringComparison.OrdinalIgnoreCase));
            if (!marked)
                throw new ArgumentException("Test storage requires a Lab3Tests or Lab3Tests-* path segment.", nameof(absolutePath));
            storageOverride = fullPath;
        }

        static void WriteJson(string path, string json)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temporary, json, new UTF8Encoding(false));
                if (File.Exists(path))
                    File.Replace(temporary, path, null);
                else
                    File.Move(temporary, path);
            }
            finally
            {
                try { if (File.Exists(temporary)) File.Delete(temporary); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        bool StorageReady()
        {
            if (storageOverride != null || !Array.Exists(Environment.GetCommandLineArgs(), argument => argument == "--lab3-self-test"))
                return true;
            Status = "Для автотесту спочатку задайте окрему папку Lab3Tests через SetStorageDirectoryForTests. Основне сховище не змінено.";
            Notify();
            return false;
        }

        bool Invalid(string message)
        {
            ++ValidationErrors;
            ++Counters.validationFailures;
            Status = message;
            Notify();
            return false;
        }

        bool StorageFailure(string message, Exception exception)
        {
            Status = message + ": " + exception.Message;
            Notify();
            return false;
        }

        static bool IsStorageError(Exception exception) => exception is IOException ||
            exception is UnauthorizedAccessException || exception is ArgumentException ||
            exception is NotSupportedException || exception is System.Security.SecurityException;

        void Notify() => Changed?.Invoke();
    }
}
