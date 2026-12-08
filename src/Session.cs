using System;
using System.Text.RegularExpressions;

enum Section { None, Title, Content, Description, SampleObservation, Value, SampleName }
enum VoiceCommand { None, StartTitle, StartContent, Stop, NextLine, StartDescription, StartValue, StartSampleObservation, StartSampleName }

sealed class Session
{
    public Section Active { get; private set; }
    public static readonly string[] Phrases = { "start title", "start content", "stop recording", "next line",
        "start description", "start readings", "start observation", "start sample name", "start sample observation",
        "start visual observation", "start observations", "start mixture", "start reading", "start value", "start values" };

    public void Select(Section section) { Active = section; }

    public static VoiceCommand Parse(string text)
    {
        string phrase = Normalize(text);
        phrase = Regex.Replace(phrase, @"^record (?:the )?", "start ");
        if (phrase == "start recording") return VoiceCommand.None;
        if (phrase == "start mixture") return VoiceCommand.StartDescription;
        if (phrase == "start reading" || phrase == "start value" || phrase == "start values") return VoiceCommand.StartValue;
        if (phrase == "start observations" || phrase == "start visual observation" || phrase == "start sample observation") return VoiceCommand.StartSampleObservation;
        int index = Array.IndexOf(Phrases, phrase);
        return (VoiceCommand)(index + 1);
    }

    public static string Normalize(string text)
    { return Regex.Replace((text ?? "").Trim().Trim('"', '“', '”').TrimEnd('.', '!', '?', ',', ':'), @"\s+", " ").ToLowerInvariant(); }

    public bool Apply(VoiceCommand command)
    {
        if (Active != Section.None)
        {
            if (command != VoiceCommand.Stop) return false;
            Active = Section.None;
            return true;
        }

        if (command == VoiceCommand.StartTitle) Active = Section.Title;
        else if (command == VoiceCommand.StartContent) Active = Section.Content;
        else if (command == VoiceCommand.StartDescription) Active = Section.Description;
        else if (command == VoiceCommand.StartValue) Active = Section.Value;
        else if (command == VoiceCommand.StartSampleObservation) Active = Section.SampleObservation;
        else if (command == VoiceCommand.StartSampleName) Active = Section.SampleName;
        else return false;
        return true;
    }
}
