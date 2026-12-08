// expect: 40 39 label7 777 old:none 1000 label39:39
// A map rebuilt through setStr keeps the parts of fresh records released right after each insert, and an old version reads back unchanged
import Ashes.Collection.Map
type Entry =
    | name: Str
    | tag: Str
    | weight: Int

let entryOf (n: Int) = Entry(name = "key" + Ashes.Text.fromInt(n), tag = "label" + Ashes.Text.fromInt(n), weight = n)

let insertEntry (n: Int) (map: MapTree(Str, (Str, Int))) =
    (let e = entryOf(n)
    in Ashes.Collection.Map.setStr(e.name)((e.tag, e.weight * 111))(map))

let recursive fill (n: Int) (limit: Int) (map: MapTree(Str, (Str, Int))) =
    if n == limit
    then map
    else
        map
        |> insertEntry(n)
        |> fill(n + 1)(limit)

let recursive noise (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else noise(n - 1)(Ashes.Text.fromInt(n) + "zzzzzzzzzzzzzzzz" :: acc)

let describe (found: Maybe((Str, Int))) =
    match found with
        | None -> "none"
        | Some((tag, weight)) -> tag + " " + Ashes.Text.fromInt(weight)

let older = fill(0)(39)(Ashes.Collection.Map.empty)

let newer = insertEntry(39)(older)

let spent = noise(1000)([])

let lastInNewer =
    match Ashes.Collection.Map.getStr("key39")(newer) with
        | None -> "none"
        | Some((tag, weight)) -> tag + ":" + Ashes.Text.fromInt(weight / 111)

Ashes.IO.print(Ashes.Text.fromInt(Ashes.Collection.Map.size(newer)) + " " + Ashes.Text.fromInt(Ashes.Collection.Map.size(older)) + " " + describe(Ashes.Collection.Map.getStr("key7")(older)) + " old:" + describe(Ashes.Collection.Map.getStr("key39")(older)) + " " + Ashes.Text.fromInt(spent) + " " + lastInNewer)
