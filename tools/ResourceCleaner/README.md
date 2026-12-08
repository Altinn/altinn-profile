## Resource list JQ transformation

Run the commands from this directory, because the filters load `af-test-ids.json` from the
directory jq is run in. `--arg env {env}` is required: it selects which list of AF-hidden test
resources to exclude. To add a new environment, add a key for it to `af-test-ids.json`
(an empty list is fine). An environment with no key makes jq fail.

Run jq from Git Bash:
`jq --arg env {env} -f transform-with-AF-filter.jq original_resourcelist-{env}.json > resourcelist.af-included-{env}.json`
`jq --arg env {env} -f transform-with-negated-AF-filter.jq original_resourcelist-{env}.json > resourcelist.af-excluded-{env}.json`


Run jq from PowerShell:

`cmd /c "jq --arg env {env} -f transform-with-AF-filter.jq original_resourcelist-{env}.json > resourcelist.af-included-{env}.json"`
`cmd /c "jq --arg env {env} -f transform-with-negated-AF-filter.jq original_resourcelist-{env}.json > resourcelist.af-excluded-{env}.json"`

## Configuration

Settings are needed, via user secrets (from the project directory):

```
dotnet user-secrets set "ProfileDbSettings-{env}:ConnectionString" <postgresql connection string>
```