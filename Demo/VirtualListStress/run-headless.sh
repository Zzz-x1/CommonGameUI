#!/bin/sh
set -eu
cd "$(dirname "$0")"
project=$(pwd)
mkdir -p Results
version=$(awk '$1 == "m_EditorVersion:" { print $2 }' ProjectSettings/ProjectVersion.txt)
# The Unity CLI supplies -batchmode and -runTests. The extra -nographics is mandatory.
"${UNITY_CLI:-unity}" test "$project" --mode PlayMode --editor-version "$version" \
    --filter ListLab.Tests --non-interactive --timeout 360 \
    --output "$project/Results/tests.xml" -- -nographics -logFile "$project/Results/editor.log"
for flag in '-batchmode' '-nographics' 'Renderer: Null Device'
do
    grep -Fq -- "$flag" Results/editor.log || { echo "Missing headless marker $flag" >&2; exit 1; }
done
test -s Results/VirtualListStress.csv && test -s Results/CachedStringKeys.csv || exit 1
echo "Reports saved to $project/Results"
