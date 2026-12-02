using System.IO;
using System.Text;
using System.Windows;
using Microsoft.Win32;

namespace Briareus.Tools.XmlSchema;

/// <summary>Provides the local document commands for the XML Schema workspace.</summary>
public partial class XmlSchemaWorkbenchView
{
    private const string XmlFilter = "XML documents (*.xml)|*.xml|All files (*.*)|*.*";
    private const string SchemaFilter = "XML Schemas (*.xsd)|*.xsd|All files (*.*)|*.*";
    private string? xmlPath;
    private string savedXml = "";
    private Encoding? xmlEncoding;
    private bool fileActionRunning;

    /// <summary>Gets whether the XML source differs from the last loaded or saved snapshot.</summary>
    private bool XmlHasChanges => !string.Equals(XmlEditor.Text, savedXml, StringComparison.Ordinal);

    /// <summary>Starts an empty XML document after confirming any unsaved changes.</summary>
    private void OnNewXml(object sender, RoutedEventArgs args)
    {
        if (!fileActionRunning && ConfirmXmlReplacement())
        {
            LoadXml("", null, null);
            XmlEditor.TextArea.Focus();
        }
    }

    /// <summary>Shows the native XML file picker.</summary>
    private async void OnOpenXml(object sender, RoutedEventArgs args) => await OpenXmlAsync();

    /// <summary>Loads a local XML document and retains the draft if opening fails.</summary>
    private async Task OpenXmlAsync()
    {
        if (fileActionRunning || !ConfirmXmlReplacement())
        {
            return;
        }

        var dialog = new OpenFileDialog { Title = "Open XML document", Filter = XmlFilter };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true)
        {
            return;
        }

        await RunFileActionAsync(async () =>
        {
            var original = XmlEditor.Text;
            var document = await XmlWorkspaceFiles.ReadAsync(dialog.FileName);
            if (original == XmlEditor.Text || ConfirmXmlReplacement())
            {
                LoadXml(document.Text, dialog.FileName, document.Encoding);
                XmlEditor.TextArea.Focus();
            }
        });
    }

    /// <summary>Applies the local file snapshot and clears undo history for the previous document.</summary>
    private void LoadXml(string source, string? path, Encoding? encoding)
    {
        savedXml = source;
        xmlPath = path;
        xmlEncoding = encoding;
        XmlEditor.Text = source;
        XmlEditor.Document.UndoStack.ClearAll();
        XmlEditor.CaretOffset = 0;
        UpdateXmlFileName();
    }

    /// <summary>Updates the current XML file label and its unsaved change indicator.</summary>
    private void UpdateXmlFileName()
    {
        var name = xmlPath ?? "Untitled.xml";
        XmlFileName.Text = XmlHasChanges ? $"{name} · Unsaved changes" : name;
    }

    /// <summary>Saves the XML document at its current location or requests a new location.</summary>
    private async void OnSaveXml(object sender, RoutedEventArgs args) => await SaveXmlAsync(forceNewPath: false);

    /// <summary>Requests a new location for the XML document.</summary>
    private async void OnSaveXmlAs(object sender, RoutedEventArgs args) => await SaveXmlAsync(forceNewPath: true);

    /// <summary>Writes a stable snapshot of the editor and leaves any subsequent edits marked as unsaved.</summary>
    private async Task SaveXmlAsync(bool forceNewPath)
    {
        if (fileActionRunning)
        {
            return;
        }

        var destination = forceNewPath || xmlPath is null
            ? ChooseSavePath("Save XML document", XmlFilter, ".xml", Path.GetFileName(xmlPath) ?? "Untitled.xml")
            : xmlPath;
        if (destination is null)
        {
            return;
        }

        await RunFileActionAsync(async () =>
        {
            var source = XmlEditor.Text;
            await XmlWorkspaceFiles.WriteAsync(destination, source, xmlEncoding);
            savedXml = source;
            xmlPath = destination;
            UpdateXmlFileName();
        });
    }

    /// <summary>Exports a single inferred schema or a complete namespace set.</summary>
    private async void OnSaveGenerated(object sender, RoutedEventArgs args)
    {
        if (fileActionRunning || inferenceResult?.Schemas is not { Count: > 0 } schemas)
        {
            return;
        }

        if (schemas.Count == 1)
        {
            var name = xmlPath is null ? schemas[0].Name : Path.GetFileNameWithoutExtension(xmlPath) + ".xsd";
            var target = ChooseSavePath("Save generated XSD", SchemaFilter, ".xsd", name);
            if (target is not null)
            {
                await RunFileActionAsync(() => XmlWorkspaceFiles.WriteAsync(target, schemas[0].Text));
            }

            return;
        }

        var dialog = new OpenFolderDialog { Title = "Choose a parent folder for the generated schema set" };
        if (dialog.ShowDialog(Window.GetWindow(this)) == true)
        {
            await RunFileActionAsync(async () =>
            {
                var destination = await XmlWorkspaceFiles.WriteSchemaSetAsync(dialog.FolderName, schemas);
                MessageBox.Show(Window.GetWindow(this), $"Saved {schemas.Count} XSD files in {destination}",
                    "Generated XSD set", MessageBoxButton.OK, MessageBoxImage.Information);
            });
        }
    }

    /// <summary>Loads a local set of XSD files selected together.</summary>
    private async void OnOpenValidationSchemas(object sender, RoutedEventArgs args)
    {
        if (fileActionRunning || !ConfirmSchemaReplacement())
        {
            return;
        }

        var dialog = new OpenFileDialog { Title = "Open XSD files for validation", Filter = SchemaFilter, Multiselect = true };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true)
        {
            return;
        }

        await RunFileActionAsync(async () =>
        {
            var paths = dialog.FileNames;
            if (paths.Length > XmlSchemaOperations.MaximumSchemas)
            {
                throw new InvalidDataException($"Choose at most {XmlSchemaOperations.MaximumSchemas} XSD files.");
            }

            var original = validationSchemas.ToArray();
            var documents = new List<XmlSchemaDocument>(paths.Length);
            foreach (var path in paths)
            {
                var document = await XmlWorkspaceFiles.ReadAsync(path);
                documents.Add(new(Path.GetFileName(path), document.Text));
            }

            if (original.SequenceEqual(validationSchemas) || ConfirmSchemaReplacement())
            {
                ReplaceValidationSchemas(documents);
            }
        });
    }

    /// <summary>Saves a local copy of the selected validation schema.</summary>
    private async void OnSaveValidationSchema(object sender, RoutedEventArgs args)
    {
        var index = ValidationSelector.SelectedIndex;
        if (fileActionRunning || index < 0)
        {
            return;
        }

        var document = validationSchemas[index];
        var path = ChooseSavePath("Save editable XSD", SchemaFilter, ".xsd", document.Name);
        if (path is not null)
        {
            await RunFileActionAsync(async () =>
            {
                await XmlWorkspaceFiles.WriteAsync(path, document.Text);
                if (index < validationSchemas.Count && ReferenceEquals(document, validationSchemas[index]))
                {
                    editedSchemas.Remove(index);
                }
            });
        }
    }

    /// <summary>Asks the operator before discarding an edited XML document.</summary>
    private bool ConfirmXmlReplacement() => !XmlHasChanges || ConfirmDiscard("Discard this XML document's unsaved changes?");

    /// <summary>Asks the operator before discarding one or more edited validation schemas.</summary>
    private bool ConfirmSchemaReplacement() => editedSchemas.Count == 0 ||
        ConfirmDiscard("Replace the validation schemas and discard their unsaved changes?");

    /// <summary>Confirms whether an edited document may be discarded.</summary>
    private bool ConfirmDiscard(string question) =>
        MessageBox.Show(Window.GetWindow(this), question, "XML Schema", MessageBoxButton.YesNo,
            MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;

    /// <summary>Prompts for a local file name with a type-appropriate extension.</summary>
    private string? ChooseSavePath(string title, string filter, string extension, string name)
    {
        var dialog = new SaveFileDialog { Title = title, Filter = filter, DefaultExt = extension, FileName = name };
        return dialog.ShowDialog(Window.GetWindow(this)) == true ? dialog.FileName : null;
    }

    /// <summary>Serializes file operations and surfaces expected file or encoding errors.</summary>
    private async Task RunFileActionAsync(Func<Task> action)
    {
        fileActionRunning = true;
        try
        {
            await action();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or InvalidDataException)
        {
            MessageBox.Show(Window.GetWindow(this), exception.Message, "XML file operation",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            fileActionRunning = false;
        }
    }
}
