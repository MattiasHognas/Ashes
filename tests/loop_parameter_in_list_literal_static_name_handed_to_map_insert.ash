// expect: a a 2 2893
// A loop's string parameter given a static string, which the loop copies onto the
// reference-counted heap at its entry, is the head of a list literal handed to a map insert in
// the back edge's argument; the literal's cell stays in the arena, so the head's retain is
// released after the insert. The map is read after 1,000 further allocations.
import Ashes.Collection.Map.MapTree
let containsName (name: Str) (names: MapTree(Str, Bool)) =
    match Ashes.Collection.Map.getStr(name)(names) with
        | Some(_present) -> true
        | None -> false

let recursive addPredecessor (name: Str) (targets: List(Str)) (added: MapTree(Str, Bool)) (predecessors: MapTree(Str, List(Str))) =
    match targets with
        | [] -> predecessors
        | target :: rest ->
            if containsName(target)(added)
            then addPredecessor(name)(rest)(added)(predecessors)
            else
                predecessors
                |> Ashes.Collection.Map.setStr(target)([name])
                |> addPredecessor(name)(rest)(Ashes.Collection.Map.setStr(target)(true)(added))

let recursive build (i: Int) acc =
    if i <= 0
    then acc
    else build(i - 1)(Ashes.Text.fromInt(i) :: acc)

let recursive joinAll acc xs =
    match xs with
        | [] -> acc
        | x :: rest -> joinAll(acc + x)(rest)

let noise (k: Int) =
    []
    |> build(k)
    |> joinAll("")
    |> Ashes.Text.length

let predecessorsOf (n: Int) =
    (let name = "a"
    in addPredecessor(name)(["b@" + Ashes.Text.fromInt(n), "c@" + Ashes.Text.fromInt(n), "b@" + Ashes.Text.fromInt(n)])(Ashes.Collection.Map.empty)(Ashes.Collection.Map.empty))

let firstOf (key: Str) (map: MapTree(Str, List(Str))) =
    match Ashes.Collection.Map.getStr(key)(map) with
        | Some(first :: _rest) -> first
        | _ -> "-"

let predecessors = predecessorsOf(7)

let width = noise(1000)

Ashes.IO.print(firstOf("b@7")(predecessors) + " " + firstOf("c@7")(predecessors) + " " + Ashes.Text.fromInt(Ashes.Collection.Map.size(predecessors)) + " " + Ashes.Text.fromInt(width))
