namespace LOMExtract;

internal sealed class ExtractOptions
{
	internal bool Lean = true;

	internal bool Enums = true;

	internal bool Persona = true;

	internal bool Portraits = true;

	internal bool Assets = true;

	internal bool Story = true;

	internal bool World = true;

	internal bool AllLanguages;

	internal string Root = string.Empty;

	internal string ForcedLanguages = string.Empty;
}
