namespace App;

/// <summary>
/// This build's own version, compared against GitHub's latest release tag by
/// <see cref="Services.UpdateChecker"/> — real user request ("l'app propose les mises à jour"). Not
/// derived automatically from anything (no CI, no installer): part of this project's existing manual
/// release routine (tools/publish-windows.sh + `gh release create vX.Y`) is bumping this to match the
/// tag being released, same moment the release notes are written.
/// </summary>
internal static class AppVersion
{
    public const string Current = "1.0";
}
