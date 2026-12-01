namespace Ruoyu.Study.Common.Constants;

public static class ClassificationConstants
{
    public const int Mistake = 1;
    public const int Homework = 2;

    public static readonly Dictionary<int, string> DisplayNames = new()
    {
        { Mistake, "错题" }, { Homework, "作业" }
    };

    public static readonly Dictionary<int, string> EnglishNames = new()
    {
        { Mistake, "MISTAKE" }, { Homework, "HOMEWORK" }
    };

}
