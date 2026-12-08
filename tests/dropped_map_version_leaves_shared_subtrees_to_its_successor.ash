// expect: 41 l7 777 l40 4440 1000 l0 0
// Releasing an old map version frees its own cells and only decrements the subtrees its successor shares, which read back intact after further allocations
import Ashes.Collection.Map
let recursive fill (n: Int) (limit: Int) (map: MapTree(Str, (Str, Int))) =
    if n == limit
    then map
    else
        map
        |> Ashes.Collection.Map.setStr("k" + Ashes.Text.fromInt(n))(("l" + Ashes.Text.fromInt(n), n * 111))
        |> fill(n + 1)(limit)

let successor (limit: Int) =
    (let old = fill(0)(limit)(Ashes.Collection.Map.empty)
    in Ashes.Collection.Map.setStr("k" + Ashes.Text.fromInt(limit))(("l" + Ashes.Text.fromInt(limit), limit * 111))(old))

let recursive noise (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else noise(n - 1)(Ashes.Text.fromInt(n) + "zzzzzzzzzzzzzzzz" :: acc)

let describe (found: Maybe((Str, Int))) =
    match found with
        | None -> "none"
        | Some((label, weight)) -> label + " " + Ashes.Text.fromInt(weight)

let kept = successor(40)

let spent = noise(1000)([])

Ashes.IO.print(Ashes.Text.fromInt(Ashes.Collection.Map.size(kept)) + " " + describe(Ashes.Collection.Map.getStr("k7")(kept)) + " " + describe(Ashes.Collection.Map.getStr("k40")(kept)) + " " + Ashes.Text.fromInt(spent) + " " + describe(Ashes.Collection.Map.getStr("k0")(kept)))
