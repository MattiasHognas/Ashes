// expect: used! a@7 a@7 2 2893
// The declining helper is used: called once, its result printed before the rest.
// A loop's string parameter, placed on the reference-counted heap after the body is lowered, is
// the head of a list literal handed to a map insert in the back edge's argument; the literal's
// cell stays in the arena, so the head's retain is released after the insert. The name is a fresh
// string the caller drops right after the call; the map is read after 1,000 further allocations.
import Ashes.Collection.Map.MapTree
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let shownThunk = Ashes.IO.write(usedThunk(0) + " ")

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
    (let name = "a@" + Ashes.Text.fromInt(n)
    in addPredecessor(name)(["b@" + Ashes.Text.fromInt(n), "c@" + Ashes.Text.fromInt(n), "b@" + Ashes.Text.fromInt(n)])(Ashes.Collection.Map.empty)(Ashes.Collection.Map.empty))

let firstOf (key: Str) (map: MapTree(Str, List(Str))) =
    match Ashes.Collection.Map.getStr(key)(map) with
        | Some(first :: _rest) -> first
        | _ -> "-"

let predecessors = predecessorsOf(7)

let width = noise(1000)

Ashes.IO.print(firstOf("b@7")(predecessors) + " " + firstOf("c@7")(predecessors) + " " + Ashes.Text.fromInt(Ashes.Collection.Map.size(predecessors)) + " " + Ashes.Text.fromInt(width))
