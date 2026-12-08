// expect: b=b3,b0 a=a4,a2,a0 1003
import Ashes.Collection.Map
let recursive addAll (names: List(Str)) (n: Int) (index: MapTree(Str, List(Str))) =
    match names with
        | [] -> index
        | name :: rest ->
            index
            |> Ashes.Collection.Map.upsertStr(name)([name + "0"])(given (existing: List(Str)) -> name + Ashes.Text.fromInt(n) :: existing)
            |> addAll(rest)(n + 1)

let recursive churn (n: Int) acc =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)("c" + Ashes.Text.fromInt(n) :: [])

let render (entry: (Str, List(Str))) =
    match entry with
        | (key, values) -> key + "=" + Ashes.Text.join(",")(values)

let kept = Ashes.Collection.Map.empty |> addAll(["a", "b", "a", "b", "a"])(0)

let churned = churn(1000)([])

Ashes.Text.join(" ")(kept
|> Ashes.Collection.Map.toList
|> Ashes.Collection.List.map(render)) + " " + Ashes.Text.fromInt(churned + 1002) |> Ashes.IO.print
