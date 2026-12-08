# Cleans up the Altinn resource list (resourceregistry .../resource/resourcelist).
#
# Keeps only resources that are in active use, then reshapes them into a slimmer
# structure.
#
# Requires the environment name as an argument, e.g. `--arg env tt02`. It selects
# which list of AF-hidden test resources in af-test-ids.json to exclude.

# Resolved relative to the directory jq is run from. A data import is wrapped in
# an array, hence the [0] below.
import "af-test-ids" as $afTestIds {search: "."};

def isTestOrg:
  # orgcode casing is inconsistent in the source data (both "acn" and "ACN" occur)
  (.hasCompetentAuthority.orgcode // "")
  | ascii_downcase
  | IN("acn", "bft");

def isRelevantResourceType:
  .resourceType
  | IN("GenericAccessResource", "AltinnApp", "MigratedApp", "CorrespondenceService");

def isAfTestResource:
  .identifier as $id
  | $afTestIds[0][$env]
  | if . == null then error("af-test-ids.json has no entry for environment \"\($env)\"") end
  | IN(.[]; $id);

map(
  select(
    (isTestOrg | not)
    and isRelevantResourceType
    and (isAfTestResource | not)
  )
  | {
      identifier,
      version,
      norwegianTitle: .title.nb,
      status,
      contactPoints,
      resourceReferences: (.resourceReferences // []),
      competentAuthority: (
        .hasCompetentAuthority
        | { name: .name.nb, organization, orgcode }
      ),
      resourceType,
      availableForType,
      authorizationReference
    }
)
