using CodinGame.Core.Pipeline;

namespace CodinGame.Tests;

public class IdeaTests
{
    // IDEE / IDÉE: the label of the older French notes, still in the journal.
    [Theory]
    [InlineData("IDEE : Aim at the apex.\nWHY: ...", "Aim at the apex.")]
    [InlineData("IDEE :\nAim at the apex.\nWHY: ...", "Aim at the apex.")]
    [InlineData("**IDEE :**\n\n**Aim at the apex.**\nWHY: ...", "Aim at the apex.")]
    [InlineData("## IDÉE : Aim at the apex.", "Aim at the apex.")]
    [InlineData("IDEA: Aim at the apex.\nWHY: ...", "Aim at the apex.")]
    [InlineData("**IDEA:**\n\nAim at the apex.\nWHY: ...", "Aim at the apex.")]
    [InlineData("Aim at the apex, without a label.", "Aim at the apex, without a label.")]
    public void Idea_is_found_on_the_same_or_the_next_line(string note, string expected) =>
        Assert.Equal(expected, Trial.IdeaOf(note));

    [Theory]
    [InlineData("IDEA: Block better.\nTARGET: blocking\nWHY: ...", "blocking")]
    [InlineData("**TARGET:** Speed.", "speed")]
    [InlineData("TARGET: the corners", null)]
    [InlineData("IDEA: no target line", null)]
    [InlineData("TARGET: `blocking` (or `speed`?)", "blocking")]
    [InlineData("TARGET:\nfinish\nWHY: ...", "finish")]
    public void Target_is_a_known_cause_or_nothing(string note, string? expected) =>
        Assert.Equal(expected, Trial.TargetOf(note));

    /// <summary>Trial 189: the thinker sent its draft (prompt format quoted, word count) and glued its answer to it.</summary>
    [Fact]
    public void The_draft_before_the_answer_is_dropped()
    {
        var response = """
            Let me recall the format of the answer:
            IDEA: one sentence.
            TARGET: one word, the cause of LOSSES.md this idea fixes.

            Let's do a word count check:
            IDEA: 26 words.
            TARGET: 1 word.
            Everything is consistent.IDEA: Score the opponent runner like ours.

            TARGET: blocking

            WHY: the blocker gets no credit for slowing it.
            """;

        var note = Trial.AnswerOf(response);

        Assert.StartsWith("IDEA: Score the opponent runner like ours.", note);
        Assert.Equal("Score the opponent runner like ours.", Trial.IdeaOf(note));
        Assert.Equal("blocking", Trial.TargetOf(note));
    }

    private const string Task = "Format of your answer:\nIDEA: one sentence.\nTARGET: one word: blocking, speed, finish, fault or other.\n";

    [Fact]
    public void A_good_note_passes_the_checks() =>
        Assert.Empty(Trial.NoteProblems("IDEA: Aim at the apex.\nTARGET: speed\nWHY: ...\nCHANGE: ...", Task, 400));

    [Theory]
    [InlineData("IDEA: one sentence.\nTARGET: speed", "copied from the format")]
    [InlineData("Aim at the apex.\nTARGET: speed", "no IDEA: line")]
    [InlineData("IDEA: Aim at the apex.\nTARGET: the corners", "no TARGET: line")]
    [InlineData("IDEA: Aim at the apex.\nWHY: ...", "no TARGET: line")]
    public void An_unusable_note_is_refused_with_the_reason(string note, string reason) =>
        Assert.Contains(Trial.NoteProblems(note, Task, 400), p => p.Contains(reason));

    [Fact]
    public void A_note_over_the_word_limit_is_refused()
    {
        var note = "IDEA: Aim at the apex.\nTARGET: speed\nWHY: " + string.Join(' ', Enumerable.Repeat("word", 30));

        Assert.Empty(Trial.NoteProblems(note, Task, 40));
        Assert.Contains(Trial.NoteProblems(note, Task, 20), p => p.Contains("words, the limit is 20"));
    }

    [Theory]
    [InlineData("**IDEA:** Aim at the apex.\nWHY: ...", "**IDEA:** Aim at the apex.\nWHY: ...")]
    [InlineData("Draft.\n## IDEA: Aim at the apex.", "## IDEA: Aim at the apex.")]
    [InlineData("IDEE : Aim at the apex.", "IDEE : Aim at the apex.")]
    public void A_single_answer_is_kept_with_its_markdown(string response, string expected) =>
        Assert.Equal(expected, Trial.AnswerOf(response));
}
