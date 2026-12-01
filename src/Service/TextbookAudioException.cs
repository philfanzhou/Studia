namespace Ruoyu.Study.Student.Service;

public sealed class TextbookAudioException(int status) : Exception("Textbook audio request failed.")
{
    public int Status { get; } = status;
    public string Code => Status switch
    {
        400 => "TEXTBOOK_AUDIO_INVALID_REQUEST",
        404 => "TEXTBOOK_AUDIO_NOT_FOUND",
        409 => "TEXTBOOK_LISTENING_CONFLICT",
        _ => "TEXTBOOK_AUDIO_UNAVAILABLE"
    };
}
