// A loop stores a record built around a key matched out of a fresh list into a map through a type
// copy of the map's setter. The record goes to the copy as it went to the generic setter, an owned
// copy released after the call, so the map keeps a reference of its own to the key: the keys are
// read back after the list is gone and a thousand further strings were allocated.
// expect: 3 fresh-a0|fresh-a0 fresh-b0|fresh-b0 fresh-c0|fresh-c0 1000
import Ashes.Collection.Map
type Reach =
    | fresh: Bool
    | parts: List(Str)

let lookup (key: Str) (table: MapTree(Str, Reach)) =
    match Ashes.Collection.Map.getStr(key)(table) with
        | Some(found) -> found
        | None -> Reach(fresh = false, parts = [])

let recursive solve (table: MapTree(Str, Reach)) (keys: List(Str)) =
    match keys with
        | [] -> table
        | key :: rest ->
            let previous = lookup(key)(table)
            in
                let merged = Reach(fresh = true, parts = key :: previous.parts)
                in
                    solve(Ashes.Collection.Map.setStr(key)(merged)(table))(rest)

let recursive churn (n: Int) (total: Int) =
    if n == 0
    then total
    else
        churn(n - 1)(total + Ashes.Text.byteLength("x" + Ashes.Text.fromInt(n)) - Ashes.Text.byteLength(Ashes.Text.fromInt(n)))

let build (seed: Int) =
    (let names = ["a", "b", "c", "a", "b", "c"]
    in
        names
        |> Ashes.Collection.List.map(given (name: Str) -> "fresh-" + name + Ashes.Text.fromInt(seed))
        |> solve(Ashes.Collection.Map.empty))

let table = build(0)

let spent = churn(1000)(0)

let show (key: Str) =
    match Ashes.Collection.Map.getStr(key)(table) with
        | Some(found) -> Ashes.Text.join("|")(found.parts)
        | None -> "none"

Ashes.IO.print(Ashes.Text.fromInt(Ashes.Collection.Map.size(table)) + " " + show("fresh-a0") + " " + show("fresh-b0") + " " + show("fresh-c0") + " " + Ashes.Text.fromInt(spent))
