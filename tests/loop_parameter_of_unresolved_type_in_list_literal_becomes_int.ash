// expect: 3
// An unannotated loop parameter in a list literal handed to a map insert: its element type is
// still unresolved when the literal's retain is recorded and resolves to Int later, so no release
// is recorded for it (a scalar has none).
import Ashes.Collection.Map
import Ashes.Collection.Map.MapTree
let recursive collect i acc (m: MapTree(Int, List(Int))) =
    if i == 0
    then m
    else
        m
        |> Map.setInt(i)([acc])
        |> collect(i - 1)(acc)

let recursive collectTagged i tag acc =
    if i == 0
    then acc
    else
        acc
        |> Map.setInt(i)([tag, i])
        |> collectTagged(i - 1)(tag)

let total (m: MapTree(Int, List(Int))) (n: Int) =
    match Map.getInt(n)(m) with
        | Some(xs) -> Ashes.Collection.List.length(xs)
        | None -> 0

let first = collect(5)(7)(Map.empty)

let second = collectTagged(5)(9)(Map.empty)

Ashes.IO.print(total(first)(3) + total(second)(2))
