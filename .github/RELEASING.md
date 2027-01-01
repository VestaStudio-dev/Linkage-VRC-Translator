# Making a release

GitHub makes the files from the public source, so everybody can see what is in them.

1. Raise the version in `src/Linkage/Linkage.csproj` and `src/Linkage.Setup/Linkage.Setup.csproj`, and describe it at the top of `CHANGELOG.md`.
2. Open **Actions → Release → Run workflow**, tick **Make a draft release**, and start it. It runs the tests, packs, installs the setup once and removes it again.
3. Look through the draft under **Releases**, add the other languages, and click **Publish release**. Nobody sees anything before that click, and installed copies hear of the new version only after it.

Without the tick it is only a try. The files are then under **Artifacts** of that run.

Every release needs all three files: the setup, the zip and `latest.json`, which holds the checksum of exactly this setup. Never swap one of them alone.

If GitHub is down, `dotnet publish src/Linkage -p:PublishProfile=Player` makes the same three files in `dist` on a PC. They are unsigned.

## Signing

Not set up yet: the files are unsigned, and everything above works without it.

It is prepared for [SignPath Foundation](https://signpath.org), which signs open source programs for free. The form is at [signpath.org/apply](https://signpath.org/apply). They want to see the [code signing policy](../README.md#code-signing-policy) first; when signing works, take out its first sentence there.

After they have accepted the project:

1. In SignPath, make two artifact configurations named `program` and `setup` from the files in [signpath](signpath).
2. On GitHub, under **Settings → Secrets and variables → Actions**, add the secret `SIGNPATH_API_TOKEN` and the variable `SIGNPATH_ORGANIZATION_ID`. If SignPath uses other names than `Linkage-VRC-Translator` and `release-signing`, also add the variables `SIGNPATH_PROJECT` and `SIGNPATH_POLICY`.

From then on, every run signs. It waits twice, up to two hours each, until the owner approves the request at SignPath: first for the program, then for the setup. In a hurry, or when SignPath is down, tick **Do not sign**.
