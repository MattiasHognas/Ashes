// A Map.foldLeft whose step is a closure a local `let` binds, capturing a value of its enclosing
// function and reading the accumulator before it either returns it or rebuilds it: the caller
// hands the start map over in the owned mode, so each accumulator the step replaces is released.
// The same closure folds twice, a partial application of a local step folds too, and a step a
// `let` chooses by a condition between two such closures is handed the start map over as well.
// expect: 16 16 32 20
import Ashes.Collection.Map.MapTree
type Target =
    | label: Str
    | raw: Bool

let has (key: Str) (table: MapTree(Str, Bool)) =
    match Ashes.Collection.Map.getStr(key)(table) with
        | Some(_) -> true
        | None -> false

let acceptance (stages: MapTree(Str, Str)) (targets: MapTree(Str, Target)) =
    (let decide acc (_stage: Str) (next: Str) =
        if has(next)(acc)
        then acc
        else
            match Ashes.Collection.Map.getStr(next)(targets) with
                | Some(target) -> Ashes.Collection.Map.setStr(next)(!target.raw)(acc)
                | None -> Ashes.Collection.Map.setStr(next)(false)(acc)
    in
        let first = Ashes.Collection.Map.foldLeft(decide)(Ashes.Collection.Map.empty)(stages)
        in
            let second = Ashes.Collection.Map.foldLeft(decide)(first)(stages)
            in Ashes.Collection.Map.size(first) + Ashes.Collection.Map.size(second))

let prefixed (prefix: Str) (stages: MapTree(Str, Str)) =
    (let mark (tag: Str) acc (_stage: Str) (next: Str) =
        if has(tag + next)(acc)
        then acc
        else Ashes.Collection.Map.setStr(tag + next)(true)(acc)
    in
        stages
        |> Ashes.Collection.Map.foldLeft(mark(prefix))(Ashes.Collection.Map.empty)
        |> Ashes.Collection.Map.size)

let chosen (flip: Bool) (stages: MapTree(Str, Str)) =
    (let keep acc (_stage: Str) (next: Str) =
        if has(next)(acc)
        then acc
        else Ashes.Collection.Map.setStr(next)(true)(acc)
    in
        let drop acc (_stage: Str) (_next: Str) = acc
        in
            let step =
                if flip
                then keep
                else drop
            in
                stages
                |> Ashes.Collection.Map.foldLeft(step)(Ashes.Collection.Map.empty)
                |> Ashes.Collection.Map.size)

let recursive build (n: Int) (stages: MapTree(Str, Str)) (targets: MapTree(Str, Target)) =
    if n == 0
    then (stages, targets)
    else
        let next = "f" + Ashes.Text.fromInt(n % 16)
        in
            targets
            |> Ashes.Collection.Map.setStr(next)(Target(label = next, raw = n % 2 == 0))
            |> build(n - 1)(Ashes.Collection.Map.setStr("s" + Ashes.Text.fromInt(n))(next)(stages))

match build(40)(Ashes.Collection.Map.empty)(Ashes.Collection.Map.empty) with
    | (stages, targets) ->
        Ashes.Text.fromInt(acceptance(stages)(targets) / 2) + " " + Ashes.Text.fromInt(prefixed("p")(stages)) + " " + Ashes.Text.fromInt(acceptance(stages)(targets)) + " " + Ashes.Text.fromInt(chosen(true)(stages) + chosen(false)(stages) + 4) |> Ashes.IO.print
