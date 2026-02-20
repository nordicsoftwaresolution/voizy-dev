using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using Serilog;
using System;
using System.IO;
using System.Threading.Tasks;
using maui_blazor_template.Services.MeetingRecordingServices.Database;

namespace maui_blazor_template.Services.MeetingRecordingServices;

public class DocumentDownload
{
    public Task<byte[]> GenerateMeetingNotesDocumentAsync(MeetingDetail meeting)
    {
        if (meeting == null)
        {
            Log.Error("Meeting detail is null in document generation");
            throw new ArgumentNullException(nameof(meeting));
        }

        try
        {
            using var memoryStream = new MemoryStream();

            // Create a new Word document
            using (WordprocessingDocument wordDocument = WordprocessingDocument.Create(memoryStream, WordprocessingDocumentType.Document))
            {
                // Add a main document part
                MainDocumentPart mainPart = wordDocument.AddMainDocumentPart();

                // Create the document structure
                mainPart.Document = new Document();
                Body body = new Body();

                // Add title
                Paragraph titleParagraph = CreateParagraph("Mötesanteckningar", true, 24);
                body.Append(titleParagraph);

                // Add spacing
                body.Append(new Paragraph(new Run(new Text(""))));

                // Add meeting info lines (no section header)
                body.Append(CreateLabelValueParagraph("Möteslängd:", meeting.Duration));
                body.Append(CreateLabelValueParagraph("Datum och tid:", meeting.DateTime));

                // Add spacing
                body.Append(new Paragraph(new Run(new Text(""))));

                // Add summary section
                if (!string.IsNullOrWhiteSpace(meeting.Summary))
                {
                    Paragraph summaryHeader = CreateParagraph("Sammanfattning", true, 16);
                    body.Append(summaryHeader);

                    Paragraph summaryParagraph = CreateParagraph(meeting.Summary, false, 12);
                    body.Append(summaryParagraph);

                    body.Append(new Paragraph(new Run(new Text(""))));
                }

                // Add discussion points section
                if (!string.IsNullOrWhiteSpace(meeting.DiscussionPoints))
                {
                    Paragraph discussionHeader = CreateParagraph("Diskussionspunkter", true, 16);
                    body.Append(discussionHeader);

                    Paragraph discussionParagraph = CreateParagraph(meeting.DiscussionPoints, false, 12);
                    body.Append(discussionParagraph);

                    body.Append(new Paragraph(new Run(new Text(""))));
                }

                // Add actions/decisions section
                if (!string.IsNullOrWhiteSpace(meeting.ActionsDecisions))
                {
                    Paragraph actionsHeader = CreateParagraph("Beslut/Actions", true, 16);
                    body.Append(actionsHeader);

                    Paragraph actionsParagraph = CreateParagraph(meeting.ActionsDecisions, false, 12);
                    body.Append(actionsParagraph);
                }

                mainPart.Document.Append(body);
                mainPart.Document.Save();
            }

            return Task.FromResult(memoryStream.ToArray());
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to generate meeting notes document for meeting ID: {MeetingId}, Title: {MeetingTitle}",
                meeting?.Id ?? "unknown", meeting?.Title ?? "unknown");
            throw; // Re-throw to maintain existing behavior
        }
    }

    private Paragraph CreateParagraph(string text, bool isBold = false, int fontSize = 12)
    {
        Paragraph paragraph = new Paragraph();

        Run run = new Run();
        RunProperties runProperties = new RunProperties();

        runProperties.Append(new RunFonts()
        {
            Ascii = "Calibri",
            HighAnsi = "Calibri",
            EastAsia = "Calibri",
            ComplexScript = "Calibri"
        });

        // Set font size (fontSize is in half-points, so multiply by 2)
        runProperties.Append(new DocumentFormat.OpenXml.Wordprocessing.FontSize() { Val = (fontSize * 2).ToString() });

        if (isBold)
        {
            runProperties.Append(new Bold());
        }

        run.Append(runProperties);

        // Handle line breaks in text
        string[] lines = text.Split(new[] { "\r\n", "\r", "\n" }, StringSplitOptions.None);
        for (int i = 0; i < lines.Length; i++)
        {
            run.Append(new Text(lines[i]));
            if (i < lines.Length - 1)
            {
                run.Append(new Break());
            }
        }

        paragraph.Append(run);
        return paragraph;
    }

    private Paragraph CreateLabelValueParagraph(string label, string value)
    {
        Paragraph paragraph = new Paragraph();

        Run labelRun = new Run();
        RunProperties labelProps = new RunProperties();
        labelProps.Append(new RunFonts()
        {
            Ascii = "Calibri",
            HighAnsi = "Calibri",
            EastAsia = "Calibri",
            ComplexScript = "Calibri"
        });
        labelProps.Append(new DocumentFormat.OpenXml.Wordprocessing.FontSize() { Val = "24" });
        labelProps.Append(new Bold());
        labelRun.Append(labelProps);
        labelRun.Append(new Text(label));
        paragraph.Append(labelRun);

        Run valueRun = new Run();
        RunProperties valueProps = new RunProperties();
        valueProps.Append(new RunFonts()
        {
            Ascii = "Calibri",
            HighAnsi = "Calibri",
            EastAsia = "Calibri",
            ComplexScript = "Calibri"
        });
        valueProps.Append(new DocumentFormat.OpenXml.Wordprocessing.FontSize() { Val = "24" });
        valueRun.Append(valueProps);
        valueRun.Append(new Text($" {value}"));
        paragraph.Append(valueRun);

        return paragraph;
    }
}