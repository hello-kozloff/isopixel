#!/usr/bin/env bash
# Downloads the Project Zomboid reference images listed in docs/modules/character-visibility/pz-references.md into
# docs/modules/character-visibility/img/ (ignored by git: the images belong to their authors). Skips files that exist.
set -uo pipefail
cd "$(dirname "$0")/.."

out=docs/modules/character-visibility/img
mkdir -p "$out"
ua="Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_7) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120 Safari/537.36"

urls=(
  "01 https://projectzomboid.com/blog/content/uploads/2017/07/cutaway.jpg"
  "02 https://projectzomboid.com/blog/content/uploads/2017/06/Wall-Tile-Transitions.jpg"
  "03 https://i.imgur.com/1y7g3qh.jpg"
  "04 https://i.imgur.com/qxPRTU0.gif"
  "05 https://i.ytimg.com/vi/QevqmPi_Jv8/maxresdefault.jpg"
  "06 https://i.ytimg.com/vi/2RLZrfTJ0bg/maxresdefault.jpg"
  "07 https://raw.githubusercontent.com/armakupub/PeekAView/main/screenshots/3_stairs_collage.jpg"
  "08 https://pzfans.com/static/uploads/walls-fade/wall-fade-rule.webp"
  "09 https://clan.akamai.steamstatic.com/images/4460946/c32100af5936a5236c5c7d00c682c88471d3ac4d.png"
  "10 https://i.imgur.com/bXt79Qq.png"
  "11 https://i.imgur.com/NBZ4x0m.png"
  "12 https://i.ytimg.com/vi/0Jds8yeTvxs/maxresdefault.jpg"
  "13 https://i.redd.it/gj0p0n8ls7gh1.png"
  "14 https://projectzomboid.com/blog/content/uploads/2017/06/deffothisone.png"
  "15 https://i.ytimg.com/vi/jvlOiAdgPE0/maxresdefault.jpg"
  "16 https://raw.githubusercontent.com/armakupub/PeekAView/main/screenshots/1_wall_comparison.jpg"
  "17 https://projectzomboid.com/blog/content/uploads/2017/11/a.jpg"
  "18 https://projectzomboid.com/blog/content/uploads/2017/11/ChrisWafter.jpg"
  "19 https://images.steamusercontent.com/ugc/1840279622917893457/997A31A881135339C83D55675B5BC859A38513BD/"
  "20 https://i.redd.it/m368hepw4fih1.png"
  "21 https://i.ytimg.com/vi/sagb4sDQzJU/maxresdefault.jpg"
  "22 https://i.ytimg.com/vi/9_0TiPQ-JQA/maxresdefault.jpg"
  "23 https://i.imgur.com/Zvcen1x.jpeg"
  "24 https://i.imgur.com/vkQcQRU.jpeg"
  "25 https://i.redd.it/30fi2s0elh8e1.png"
  "26 https://i.redd.it/5ps9btyflh8e1.png"
  "27 https://raw.githubusercontent.com/armakupub/PeekAView/main/screenshots/2_tree_comparison.jpg"
  "28 https://images.steamusercontent.com/ugc/13607881997666976382/89BFC0176385B43E7149EDA20977807A0C3AF7CF/"
  "29 https://i.imgur.com/du8chff.jpeg"
  "30 https://i.ytimg.com/vi/hdklsRfi8zc/maxresdefault.jpg"
  "31 https://i.imgur.com/lpUPnhk.jpeg"
  "32 https://i.imgur.com/YsNzbjE.jpeg"
  "33 https://images.steamusercontent.com/ugc/9816421351837722609/9B4F17BC88484648E0D65C8088C9E400CC191894/"
  "34 https://projectzomboid.com/blog/content/uploads/2026/07/blog-01-lighting.jpg"
  "35 https://clan.akamai.steamstatic.com/images/4460946/3b14a77a54d6b7023d8116f54a2c20d82c3de889.png"
)

failed=0
for entry in "${urls[@]}"; do
  n="${entry%% *}"
  url="${entry#* }"
  name="${url##*/}"
  ext="${name##*.}"
  [[ "$name" == "$ext" || ${#ext} -gt 4 ]] && ext=png
  file="$out/$n.$ext"
  if [[ -s "$file" ]]; then
    continue
  fi
  if curl -fsSL --retry 3 --retry-delay 5 -A "$ua" -o "$file" "$url"; then
    echo "ok   $n $url"
  else
    echo "FAIL $n $url" >&2
    rm -f "$file"
    failed=$((failed + 1))
  fi
  sleep 1
done

echo "done, $failed failed"
[[ $failed -eq 0 ]]
