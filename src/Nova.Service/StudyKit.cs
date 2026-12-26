using System.Text.Json;
using System.Text.RegularExpressions;
using Nova.Core;
using Nova.Core.Guardian;

namespace Nova.Service;

public sealed class Flashcard
{
    public string Id { get; set; } = Guid.NewGuid().ToString("n")[..8];
    public string Front { get; set; } = "";
    public string Back { get; set; } = "";
    public string Topic { get; set; } = "General";
    public int Hits { get; set; }
    public int Misses { get; set; }
    public int Step { get; set; }
}

public sealed class ExamEntry
{
    public string Id { get; set; } = Guid.NewGuid().ToString("n")[..8];
    public string Subject { get; set; } = "";
    public string Date { get; set; } = ""; // yyyy-MM-dd
    public List<string> WeakTopics { get; set; } = [];
    public List<string> MasteredTopics { get; set; } = [];
}

public sealed class QuizQuestion
{
    public string Prompt { get; set; } = "";
    public string[] Options { get; set; } = [];
    public string Answer { get; set; } = "";
    public string Explanation { get; set; } = "";
    public string Topic { get; set; } = "";
    public string? UserAnswer { get; set; }
    public bool? Correct { get; set; }
}

public sealed class StudyData
{
    public string Subject { get; set; } = "General Study";
    public string Goal { get; set; } = "Focused session";
    public int TodayMinutes { get; set; }
    public int SessionsDone { get; set; }
    public int StreakDays { get; set; }
    public string LastStudyDate { get; set; } = "";
    public bool GuardOn { get; set; } = true;
    public int QuizTotal { get; set; }
    public int QuizCorrect { get; set; }
    public List<Flashcard> Cards { get; set; } = [];
    public List<ExamEntry> Exams { get; set; } = [];
    public string NoteTitle { get; set; } = "";
    public string NoteBody { get; set; } = "";
}

/// <summary>
/// Full Deep Focus Study Hub backend: session &amp; streak tracker, Pomodoro cycles (linked to TimerPanel),
/// distraction guard, spaced-repetition flashcards, pinned formula notes, quiz score tracking, and exam tracker.
/// Persists cleanly in Settings JSON ("study.state") with zero SQLite schema changes.
/// </summary>
public sealed partial class StudyKit(Kernel k)
{
    const string StateKey = "study.state";
    readonly Lock _gate = new();
    StudyData? _data;
    DateTimeOffset? _sessionStarted;
    string? _activeTimerId;
    string _phase = "idle"; // idle | focus | break
    DateTime _lastNudge = DateTime.MinValue;
    int _cardIndex;
    bool _cardFlipped;
    List<QuizQuestion> _quiz = [];
    string _quizTopic = "Quiz";
    bool _quizWithOptions = true, _quizRevealed, _quizFinished;
    int _quizIndex, _quizRunCorrect, _quizRunTotal;

    public bool SessionActive { get { lock (_gate) return _sessionStarted != null; } }
    public bool GuardOn { get { lock (_gate) return Load().GuardOn; } }
    public string Phase { get { lock (_gate) return _phase; } }

    StudyData Load()
    {
        if (_data != null) return _data;
        var raw = k.Settings.Get(StateKey, "");
        if (!string.IsNullOrWhiteSpace(raw))
        {
            try { _data = JsonSerializer.Deserialize<StudyData>(raw) ?? new(); }
            catch { _data = new(); }
        }
        else _data = new();

        var today = k.Clock.Now.LocalDateTime.ToString("yyyy-MM-dd");
        if (_data.LastStudyDate.Length > 0 && _data.LastStudyDate != today)
        {
            var yesterday = k.Clock.Now.LocalDateTime.Date.AddDays(-1).ToString("yyyy-MM-dd");
            if (_data.LastStudyDate != yesterday) _data.StreakDays = 0;
            _data.TodayMinutes = 0;
            _data.SessionsDone = 0;
        }
        return _data;
    }

    void Save(StudyData d)
    {
        _data = d;
        k.Settings.Set(StateKey, JsonSerializer.Serialize(d), Origin.Owner);
    }

    void TouchStreak(StudyData d)
    {
        var today = k.Clock.Now.LocalDateTime.ToString("yyyy-MM-dd");
        if (d.LastStudyDate == today) return;
        var yesterday = k.Clock.Now.LocalDateTime.Date.AddDays(-1).ToString("yyyy-MM-dd");
        d.StreakDays = d.LastStudyDate == yesterday ? d.StreakDays + 1 : 1;
        d.LastStudyDate = today;
    }

    public int ElapsedMinutesNow()
    {
        lock (_gate)
        {
            if (_sessionStarted is not { } s) return 0;
            return Math.Max(0, (int)(k.Clock.Now - s).TotalMinutes);
        }
    }

    public object HubPayload()
    {
        lock (_gate)
        {
            var d = Load();
            var nextExam = d.Exams
                .Select(e => (Exam: e, Ok: DateTime.TryParse(e.Date, out var dt), Dt: DateTime.TryParse(e.Date, out var dt2) ? dt2 : DateTime.MaxValue))
                .Where(x => x.Ok && x.Dt.Date >= k.Clock.Now.LocalDateTime.Date)
                .OrderBy(x => x.Dt)
                .FirstOrDefault();
            var examText = nextExam.Exam != null
                ? $"{nextExam.Exam.Subject} in {(nextExam.Dt.Date - k.Clock.Now.LocalDateTime.Date).Days}d"
                : "";
            return new
            {
                subject = d.Subject,
                goal = d.Goal,
                todayMinutes = d.TodayMinutes + ElapsedMinutesNow(),
                sessionsDone = d.SessionsDone,
                streakDays = d.StreakDays,
                guardOn = d.GuardOn,
                phase = _phase,
                cardCount = d.Cards.Count,
                nextExam = examText,
                quizScore = d.QuizTotal > 0 ? $"{d.QuizCorrect}/{d.QuizTotal}" : "",
            };
        }
    }

    public void BroadcastHub(bool open = false) => k.Pipe.Broadcast(open ? "study.show" : "study.state", HubPayload());

    public void StartSession(string? subject = null, string? goal = null)
    {
        lock (_gate)
        {
            var d = Load();
            if (!string.IsNullOrWhiteSpace(subject)) d.Subject = subject.Trim();
            if (!string.IsNullOrWhiteSpace(goal)) d.Goal = goal.Trim();
            _sessionStarted ??= k.Clock.Now;
            TouchStreak(d);
            Save(d);
        }
        BroadcastHub(open: true);
    }

    public string EndSession()
    {
        int added, totalMin, sessions, streak, qOk, qTot;
        string subj;
        lock (_gate)
        {
            var d = Load();
            added = _sessionStarted is { } st ? Math.Max(0, (int)Math.Round((k.Clock.Now - st).TotalMinutes)) : 0;
            _sessionStarted = null;
            _phase = "idle";
            if (added > 0)
            {
                TouchStreak(d);
                d.TodayMinutes += added;
                if (added >= 15) d.SessionsDone++;
                Save(d);
            }
            totalMin = d.TodayMinutes;
            sessions = d.SessionsDone;
            streak = d.StreakDays;
            subj = d.Subject;
            qOk = d.QuizCorrect;
            qTot = d.QuizTotal;
        }
        k.Pipe.Broadcast("study.hide");
        var quiz = qTot > 0 ? $" Quiz score: {qOk}/{qTot}." : "";
        return $"Study session logged ({subj}): +{added} min (today {totalMin} min, {sessions} session{(sessions == 1 ? "" : "s")}, {streak}-day streak).{quiz}";
    }

    public void SetGoal(string? subject, string? goal)
    {
        lock (_gate)
        {
            var d = Load();
            if (!string.IsNullOrWhiteSpace(subject)) d.Subject = subject.Trim();
            if (!string.IsNullOrWhiteSpace(goal)) d.Goal = goal.Trim();
            TouchStreak(d);
            Save(d);
        }
        BroadcastHub(open: false);
    }

    public bool ToggleGuard(bool? on = null)
    {
        bool now;
        lock (_gate)
        {
            var d = Load();
            now = on ?? !d.GuardOn;
            d.GuardOn = now;
            Save(d);
        }
        BroadcastHub(open: false);
        return now;
    }

    public string StartPomodoro(int focusMinutes, string phase = "focus", string? label = null, string lang = "en")
    {
        focusMinutes = Math.Clamp(focusMinutes, 1, 180);
        var name = !string.IsNullOrWhiteSpace(label) ? label.Trim() : phase == "break" ? "Study Break" : $"Focus: {Load().Subject}";
        lock (_gate)
        {
            if (_activeTimerId != null) k.Reminders.Cancel(_activeTimerId);
            var r = k.Reminders.Add(k.Clock.Now.AddMinutes(focusMinutes), name, "timer", lang);
            _activeTimerId = r.Id;
            _phase = phase;
            if (phase == "focus")
            {
                var d = Load();
                TouchStreak(d);
                d.SessionsDone++;
                Save(d);
            }
        }
        BroadcastHub(open: false);
        return $"{(phase == "break" ? "Break" : "Focus")} timer started for {focusMinutes} minutes ({name}).";
    }

    public void StopPomodoro()
    {
        lock (_gate)
        {
            if (_activeTimerId != null) { k.Reminders.Cancel(_activeTimerId); _activeTimerId = null; }
            _phase = "idle";
        }
        BroadcastHub(open: false);
    }

    // ---- Distraction Guard ----
    [GeneratedRegex(@"\b(instagram|tiktok|netflix|twitch|reddit|twitter|x\.com|facebook|steam|valorant|fortnite|minecraft|roblox|shorts|memes|gaming)\b", RegexOptions.IgnoreCase)]
    private static partial Regex DistractRx();
    [GeneratedRegex(@"\b(tutorial|lecture|course|learn|dsa|algorithm|math|physics|chemistry|coding|programming|cs|exam|revision|study|documentation|docs|leetcode)\b", RegexOptions.IgnoreCase)]
    private static partial Regex StudyRx();

    public static bool IsDistracting(string title, string app)
    {
        var combined = $"{app} {title}";
        if (string.IsNullOrWhiteSpace(combined) || StudyRx().IsMatch(combined)) return false;
        return DistractRx().IsMatch(combined);
    }

    public string? CheckDistraction(string title, string app)
    {
        lock (_gate)
        {
            if (!k.Assistant.DeepFocusActive || !Load().GuardOn || _phase == "break") return null;
            if ((DateTime.UtcNow - _lastNudge).TotalMinutes < 4) return null;
            if (!IsDistracting(title, app)) return null;
            _lastNudge = DateTime.UtcNow;
            return $"Focus Guard: “{title}” looks distracting. Want to return to {Load().Subject}?";
        }
    }

    // ---- Flashcards (spaced repetition) ----
    public void SetFlashcards(IEnumerable<Flashcard> cards, bool open = true)
    {
        lock (_gate)
        {
            var d = Load();
            d.Cards = [.. cards.Where(c => !string.IsNullOrWhiteSpace(c.Front) && !string.IsNullOrWhiteSpace(c.Back)).Take(40)];
            _cardIndex = 0;
            _cardFlipped = false;
            Save(d);
        }
        BroadcastFlashcards(open);
        BroadcastHub(open: false);
    }

    public object FlashcardPayload()
    {
        lock (_gate)
        {
            var d = Load();
            if (d.Cards.Count == 0)
                return new { count = 0, index = 0, flipped = false, topic = d.Subject, front = "", back = "", hits = 0, misses = 0 };
            _cardIndex = Math.Clamp(_cardIndex, 0, d.Cards.Count - 1);
            var c = d.Cards[_cardIndex];
            return new { count = d.Cards.Count, index = _cardIndex, flipped = _cardFlipped, topic = c.Topic, front = c.Front, back = c.Back, hits = c.Hits, misses = c.Misses };
        }
    }

    public void BroadcastFlashcards(bool open = false) => k.Pipe.Broadcast(open ? "flashcards.show" : "flashcards.state", FlashcardPayload());

    public void FlipCard()
    {
        lock (_gate) _cardFlipped = !_cardFlipped;
        BroadcastFlashcards(false);
    }

    public void StepCard(int delta)
    {
        lock (_gate)
        {
            var d = Load();
            if (d.Cards.Count == 0) return;
            _cardIndex = (_cardIndex + delta + d.Cards.Count) % d.Cards.Count;
            _cardFlipped = false;
        }
        BroadcastFlashcards(false);
    }

    public void GradeCard(bool gotIt)
    {
        lock (_gate)
        {
            var d = Load();
            if (d.Cards.Count == 0) return;
            _cardIndex = Math.Clamp(_cardIndex, 0, d.Cards.Count - 1);
            var card = d.Cards[_cardIndex];
            d.Cards.RemoveAt(_cardIndex);
            if (gotIt)
            {
                card.Hits++;
                card.Step++;
                d.Cards.Add(card); // push mastered card to the back
            }
            else
            {
                card.Misses++;
                card.Step = 0;
                var reinsert = Math.Min(d.Cards.Count, 2); // bring missed card back very soon
                d.Cards.Insert(reinsert, card);
            }
            _cardIndex = Math.Min(_cardIndex, d.Cards.Count - 1);
            _cardFlipped = false;
            Save(d);
        }
        BroadcastFlashcards(false);
    }

    public void ClearFlashcards()
    {
        lock (_gate) { var d = Load(); d.Cards.Clear(); _cardIndex = 0; _cardFlipped = false; Save(d); }
        k.Pipe.Broadcast("flashcards.hide");
        BroadcastHub(false);
    }

    // ---- Quiz score tracking ----
    public string RecordQuiz(bool correct, string? weakTopic = null)
    {
        lock (_gate)
        {
            var d = Load();
            d.QuizTotal++;
            if (correct) d.QuizCorrect++;
            if (!correct && !string.IsNullOrWhiteSpace(weakTopic))
            {
                var ex = d.Exams.FirstOrDefault(e => e.Subject.Equals(d.Subject, StringComparison.OrdinalIgnoreCase));
                if (ex != null && !ex.WeakTopics.Contains(weakTopic.Trim(), StringComparer.OrdinalIgnoreCase))
                    ex.WeakTopics.Add(weakTopic.Trim());
            }
            Save(d);
            BroadcastHub(false);
            return $"Quiz score: {d.QuizCorrect}/{d.QuizTotal}";
        }
    }

    public void ResetQuiz()
    {
        lock (_gate) { var d = Load(); d.QuizTotal = 0; d.QuizCorrect = 0; Save(d); }
        BroadcastHub(false);
    }

    // ---- On-screen interactive Quiz (MCQ with options OR Open-ended without options + Results summary) ----
    public void StartQuiz(string topic, IEnumerable<QuizQuestion> questions, bool withOptions = true)
    {
        var list = questions
            .Where(q => !string.IsNullOrWhiteSpace(q.Prompt) && !string.IsNullOrWhiteSpace(q.Answer))
            .Take(20)
            .ToList();
        if (list.Count == 0) return;
        lock (_gate)
        {
            _quizTopic = string.IsNullOrWhiteSpace(topic) ? Load().Subject : topic.Trim();
            _quiz = list;
            _quizWithOptions = withOptions && list.Any(q => q.Options.Length >= 2);
            _quizIndex = 0;
            _quizRevealed = false;
            _quizFinished = false;
            _quizRunCorrect = 0;
            _quizRunTotal = 0;
        }
        BroadcastQuiz(open: true);
    }

    public object QuizPayload()
    {
        lock (_gate)
        {
            if (_quiz.Count == 0)
                return new { count = 0, index = 0, topic = _quizTopic, withOptions = _quizWithOptions, revealed = false, finished = false, runCorrect = 0, runTotal = 0, prompt = "", options = Array.Empty<string>(), answer = "", explanation = "", userAnswer = "", correct = (bool?)null, hasOptions = false, marks = Array.Empty<bool?>(), weakTopics = Array.Empty<string>() };
            var idx = Math.Clamp(_quizIndex, 0, _quiz.Count - 1);
            var q = _quiz[idx];
            var weak = _quiz.Where(x => x.Correct == false && !string.IsNullOrWhiteSpace(x.Topic)).Select(x => x.Topic).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            return new
            {
                count = _quiz.Count,
                index = idx,
                topic = _quizTopic,
                withOptions = _quizWithOptions,
                hasOptions = q.Options.Length >= 2,
                revealed = _quizRevealed,
                finished = _quizFinished,
                runCorrect = _quizRunCorrect,
                runTotal = _quizRunTotal,
                prompt = q.Prompt,
                options = q.Options,
                answer = q.Answer,
                explanation = q.Explanation,
                userAnswer = q.UserAnswer ?? "",
                correct = q.Correct,
                marks = _quiz.Select(x => x.Correct).ToArray(),
                weakTopics = weak,
            };
        }
    }

    public void BroadcastQuiz(bool open = false) => k.Pipe.Broadcast(open ? "quiz.show" : "quiz.state", QuizPayload());

    static bool MatchesAnswer(QuizQuestion q, string picked)
    {
        var p = picked.Trim();
        var a = q.Answer.Trim();
        if (p.Equals(a, StringComparison.OrdinalIgnoreCase)) return true;
        // Support letter selection ("A", "B", "C", "D") when Options are present.
        if (p.Length == 1 && char.ToUpperInvariant(p[0]) is >= 'A' and <= 'F' && q.Options.Length >= 2)
        {
            int idx = char.ToUpperInvariant(p[0]) - 'A';
            if (idx >= 0 && idx < q.Options.Length)
            {
                var opt = q.Options[idx].Trim();
                if (opt.Equals(a, StringComparison.OrdinalIgnoreCase)) return true;
                if (a.Length == 1 && char.ToUpperInvariant(a[0]) == char.ToUpperInvariant(p[0])) return true;
            }
        }
        if (a.Length == 1 && char.ToUpperInvariant(a[0]) is >= 'A' and <= 'F' && q.Options.Length >= 2)
        {
            int aIdx = char.ToUpperInvariant(a[0]) - 'A';
            if (aIdx >= 0 && aIdx < q.Options.Length && q.Options[aIdx].Trim().Equals(p, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    public (bool Correct, string Answer, string Explanation) AnswerQuiz(string choice, bool? overrideCorrect = null)
    {
        bool ok; string ans, exp; string? weakTopic = null;
        lock (_gate)
        {
            if (_quiz.Count == 0 || _quizFinished) return (false, "", "");
            var q = _quiz[Math.Clamp(_quizIndex, 0, _quiz.Count - 1)];
            if (q.Correct != null) return (q.Correct.Value, q.Answer, q.Explanation);
            ok = overrideCorrect ?? MatchesAnswer(q, choice);
            q.UserAnswer = choice.Trim();
            q.Correct = ok;
            _quizRevealed = true;
            _quizRunTotal++;
            if (ok) _quizRunCorrect++;
            else weakTopic = string.IsNullOrWhiteSpace(q.Topic) ? _quizTopic : q.Topic;
            ans = q.Answer;
            exp = q.Explanation;
        }
        RecordQuiz(ok, weakTopic);
        BroadcastQuiz(false);
        return (ok, ans, exp);
    }

    public void RevealQuiz()
    {
        lock (_gate) { if (_quiz.Count == 0) return; _quizRevealed = true; }
        BroadcastQuiz(false);
    }

    public void NextQuiz()
    {
        lock (_gate)
        {
            if (_quiz.Count == 0) return;
            if (_quizIndex + 1 < _quiz.Count)
            {
                _quizIndex++;
                _quizRevealed = _quiz[_quizIndex].Correct != null;
            }
            else _quizFinished = true;
        }
        BroadcastQuiz(false);
    }

    public void FinishQuiz()
    {
        lock (_gate) { if (_quiz.Count > 0) _quizFinished = true; }
        BroadcastQuiz(false);
    }

    public void RetryQuiz()
    {
        lock (_gate)
        {
            foreach (var q in _quiz) { q.UserAnswer = null; q.Correct = null; }
            _quizIndex = 0;
            _quizRevealed = false;
            _quizFinished = false;
            _quizRunCorrect = 0;
            _quizRunTotal = 0;
        }
        BroadcastQuiz(false);
    }

    public void ToggleQuizOptions()
    {
        lock (_gate)
        {
            if (_quiz.Any(q => q.Options.Length >= 2))
                _quizWithOptions = !_quizWithOptions;
        }
        BroadcastQuiz(false);
    }

    public void CloseQuiz() => k.Pipe.Broadcast("quiz.hide");

    // ---- Pinned holographic study note ----
    public void PinNote(string title, string body)
    {
        lock (_gate)
        {
            var d = Load();
            d.NoteTitle = string.IsNullOrWhiteSpace(title) ? "Study Note" : title.Trim();
            d.NoteBody = body.Trim();
            Save(d);
            k.Pipe.Broadcast("note.show", new { title = d.NoteTitle, body = d.NoteBody });
        }
    }

    public void ClearNote()
    {
        lock (_gate) { var d = Load(); d.NoteTitle = ""; d.NoteBody = ""; Save(d); }
        k.Pipe.Broadcast("note.hide");
    }

    // ---- Exam & Syllabus Tracker ----
    public ExamEntry AddExam(string subject, string dateIso, bool scheduleReminders = true)
    {
        var entry = new ExamEntry { Subject = subject.Trim(), Date = dateIso.Trim() };
        lock (_gate)
        {
            var d = Load();
            d.Exams.RemoveAll(e => e.Subject.Equals(entry.Subject, StringComparison.OrdinalIgnoreCase));
            d.Exams.Add(entry);
            Save(d);
        }
        if (scheduleReminders && DateTime.TryParse(dateIso, out var examDt))
        {
            var now = k.Clock.Now;
            foreach (var days in new[] { 7, 3, 1 })
            {
                var at = new DateTimeOffset(examDt.Date.AddDays(-days).AddHours(9), now.Offset);
                if (at > now) k.Reminders.Add(at, $"Revise {entry.Subject} (exam in {days} day{(days == 1 ? "" : "s")})", "note", "en");
            }
        }
        BroadcastHub(false);
        return entry;
    }

    public bool RemoveExam(string subject)
    {
        int n;
        lock (_gate) { var d = Load(); n = d.Exams.RemoveAll(e => e.Subject.Equals(subject.Trim(), StringComparison.OrdinalIgnoreCase)); Save(d); }
        BroadcastHub(false);
        return n > 0;
    }

    public List<ExamEntry> ListExams() { lock (_gate) return [.. Load().Exams]; }

    public bool MarkTopic(string subject, string topic, string status)
    {
        lock (_gate)
        {
            var d = Load();
            var ex = d.Exams.FirstOrDefault(e => e.Subject.Contains(subject.Trim(), StringComparison.OrdinalIgnoreCase));
            if (ex == null) return false;
            var t = topic.Trim();
            ex.WeakTopics.RemoveAll(x => x.Equals(t, StringComparison.OrdinalIgnoreCase));
            ex.MasteredTopics.RemoveAll(x => x.Equals(t, StringComparison.OrdinalIgnoreCase));
            if (status.Equals("weak", StringComparison.OrdinalIgnoreCase)) ex.WeakTopics.Add(t);
            else if (status.Equals("mastered", StringComparison.OrdinalIgnoreCase)) ex.MasteredTopics.Add(t);
            Save(d);
            return true;
        }
    }

    public string TutorPrompt()
    {
        lock (_gate)
        {
            var d = Load();
            var exams = d.Exams.Count > 0 ? $" Upcoming exams: {string.Join(", ", d.Exams.Select(e => $"{e.Subject} ({e.Date})"))}" : "";
            return $"DEEP FOCUS STUDY HUB (ACTIVE). Subject: {d.Subject}. Goal: {d.Goal}. Today: {d.TodayMinutes + ElapsedMinutesNow()} min, {d.StreakDays}-day streak, Guard {(d.GuardOn ? "ON" : "OFF")}.{exams} " +
                   "Act as a sharp, patient tutor: explain concepts step-by-step (use explain for visual topics). On math/coding problems from UploadPanel or Camera, give a short HINT first unless the owner asks for the full solution. Proactively use study_pomodoro, study_flashcards, study_note, study_quiz, and study_exam when helpful.";
        }
    }
}
