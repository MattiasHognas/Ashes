// A loop builds an arena record over a matched key and stores it in a map twice, under two keys.
// Each store copies the record onto the reference-counted heap with references of its own, so the
// record's arena cells keep nothing and the key is released with the list it was matched from.
// expect: 36
import Ashes.Collection.Map
type Reach =
    | fresh: Bool
    | parts: List(Str)

let lookup (key: Str) (table: MapTree(Str, Reach)) =
    match Ashes.Collection.Map.getStr(key)(table) with
        | Some(found) -> found
        | None -> Reach(fresh = false, parts = [])

let recursive solve (table: MapTree(Str, Reach)) (keys: List(Str)) (fuel: Int) =
    match keys with
        | [] -> table
        | key :: rest ->
            if fuel <= 0
            then table
            else
                let previous = lookup(key)(table)
                in
                    let merged = Reach(fresh = true, parts = key :: previous.parts)
                    in
                        if Ashes.Collection.List.length(previous.parts) > 1
                        then solve(table)(rest)(fuel - 1)
                        else
                            solve(table
                            |> Ashes.Collection.Map.setStr(key + "x")(merged)
                            |> Ashes.Collection.Map.setStr(key)(merged))(rest)(fuel - 1)

let run (seed: Int) =
    Ashes.Collection.Map.size(solve(Ashes.Collection.Map.empty)(["flint", "coal", "flint", "flint", "coal", "flint", "flint"])(11)) + seed

let recursive rounds (n: Int) (total: Int) =
    if n == 0
    then total
    else rounds(n - 1)(total + run(8))

0
|> rounds(3)
|> Ashes.IO.print
