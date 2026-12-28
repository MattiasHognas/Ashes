// expect: f0,f1,f2,f3,k,/k,/k,s1,s2,s3,s4,s5,s6,;f0,f1,f2,f3,s1,s2,s3,s4,s5,s6,;a,b,c,/a2,b2,c2,;5492
// A fold's step a `let` chooses by a condition between top-level functions that hand the
// accumulator over: the start map is handed over in the owned mode, so each map the step replaces is
// released. The result starts the next fold, and a loop folds over texts that differ in every round.
import Ashes.Collection.Map.MapTree
let has (key: Str) (table: MapTree(Str, Bool)) =
    match Ashes.Collection.Map.getStr(key)(table) with
        | Some(_) -> true
        | None -> false

let keep acc (_stage: Str) (next: Str) =
    if has(next)(acc)
    then acc
    else Ashes.Collection.Map.setStr(next)(true)(acc)

let drop acc (_stage: Str) (_next: Str) = acc

let always acc (stage: Str) (_next: Str) = Ashes.Collection.Map.setStr(stage)(false)(acc)

let one acc (k: Str) = Ashes.Collection.Map.setStr(k)(true)(acc)

let two acc (k: Str) =
    if has(k)(acc)
    then acc
    else Ashes.Collection.Map.setStr(k + "2")(true)(acc)

let keysOf (table: MapTree(Str, Bool)) =
    Ashes.Collection.Map.foldLeft(given (acc) ->
        given (k) ->
            given (_v) -> acc + k + ",")("")(table)

let nested (n: Int) (stages: MapTree(Str, Str)) (seed: MapTree(Str, Bool)) =
    (let step =
        if n == 1
        then keep
        else
            if n == 2
            then drop
            else always
    in Ashes.Collection.Map.foldLeft(step)(seed)(stages))

let chained (n: Bool) (stages: MapTree(Str, Str)) =
    (let step =
        if n
        then keep
        else drop
    in
        let first = Ashes.Collection.Map.foldLeft(step)(Ashes.Collection.Map.empty)(stages)
        in
            let second = Ashes.Collection.Map.foldLeft(step)(first)(stages)
            in Ashes.Collection.Map.foldLeft(always)(second)(stages))

let listed (n: Bool) (keys: List(Str)) =
    (let step =
        if n
        then one
        else two
    in Ashes.Collection.List.foldLeft(step)(Ashes.Collection.Map.empty)(keys))

let seedOf (key: Str) = Ashes.Collection.Map.setStr(key)(true)(Ashes.Collection.Map.empty)

let recursive go (n: Int) (stages: MapTree(Str, Str)) (acc: Int) =
    if n == 0
    then acc
    else
        let result =
            "k" + Ashes.Text.fromInt(n)
            |> seedOf
            |> nested(n % 2 + 1)(stages)
        in
            go(n - 1)(stages)(acc + Ashes.Collection.Map.size(result) + Ashes.Text.byteLength(keysOf(result)))

let recursive build (n: Int) (stages: MapTree(Str, Str)) =
    if n == 0
    then stages
    else
        stages
        |> Ashes.Collection.Map.setStr("s" + Ashes.Text.fromInt(n))("f" + Ashes.Text.fromInt(n % 4))
        |> build(n - 1)

let stages = build(6)(Ashes.Collection.Map.empty)

let folded =
    keysOf("k"
    |> seedOf
    |> nested(1)(stages)) + "/" + keysOf("k"
    |> seedOf
    |> nested(2)(stages)) + "/" + keysOf("k"
    |> seedOf
    |> nested(3)(stages))

let lists =
    keysOf(listed(true)(["a", "b", "a", "c"])) + "/" + keysOf(listed(false)(["a", "b", "a", "c"]))

Ashes.IO.print(folded + ";" + keysOf(chained(true)(stages)) + ";" + lists + ";" + Ashes.Text.fromInt(go(400)(stages)(0)))
