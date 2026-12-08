# Cleans up the Altinn resource list (resourceregistry .../resource/resourcelist).
#
# This is the complement of transform-with-AF-filter.jq: it keeps exactly the
# resources that script drops, i.e. everything that belongs to a test org, has an
# irrelevant resource type, or is listed as an
# AF-hidden test resource for the environment. Keep the two predicates in sync.
#
# Requires the environment name as an argument, e.g. `--arg env tt02`. It selects
# which list of AF-hidden test resources in af-test-ids.json to use.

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
    (
      (isTestOrg | not)
      and isRelevantResourceType
      and (isAfTestResource | not)
    )
    | not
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
