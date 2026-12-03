#!/usr/bin/env bash
# Downloads the IHO S-58 Ed 8.0 test datasets into a local cache for the
# S58TestDatasetTests in tests/EncDotNet.S100.Datasets.S57.Tests. The cells are
# IHO material: don't commit them.
#
# Usage: tools/s58-checks/fetch-test-datasets.sh [cache-dir]
# The default cache is ~/.cache/encdotnet/s58. The tests look there, or in
# $ENCDOTNET_S58_TESTDATA when it is set. Needs gh (GitHub CLI) and unzip.
set -euo pipefail

repo="iho-ohi/ENCWG-S58-ENC-Validation-Checks"
cache="${1:-$HOME/.cache/encdotnet/s58}"
mkdir -p "$cache"

# The zip is over 1 MB, so fetch it through the blob API by its sha.
sha=$(gh api "repos/$repo/git/trees/HEAD?recursive=1" \
  --jq '.tree[] | select(.path | test("TestDataSets.*\\.zip$")) | .sha' | head -n 1)
if [ -z "$sha" ]; then
  echo "No test dataset zip found in $repo." >&2
  exit 1
fi

zip="$cache/s58-test-datasets.zip"
gh api "repos/$repo/git/blobs/$sha" -H 'Accept: application/vnd.github.raw' > "$zip"
unzip -q -o "$zip" -d "$cache"
rm "$zip"
echo "S-58 test datasets in $cache"
