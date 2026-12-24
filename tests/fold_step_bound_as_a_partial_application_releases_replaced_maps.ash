// expect: pf0,pf1,pf2,pf3,/k,pf0pz,pf1pz,pf2pz,pf3pz,/k,/pef0,pef1,pef2,pef3,;8304
// A fold's step a `let` binds as a partial application of a function that hands the accumulator over,
// with one and with two values applied, alone or chosen by a condition beside a plain function: the
// start map is handed over, so each map the step replaces is released.
import Ashes.Collection.Map.MapTree
let has (key: Str) (table: MapTree(Str, Bool)) =
    match Ashes.Collection.Map.getStr(key)(table) with
        | Some(_) -> true
        | None -> false

let keep acc (_stage: Str) (next: Str) =
    if has(next)(acc)
    then acc
    else Ashes.Collection.Map.setStr(next)(true)(acc)

let mark (tag: Str) acc (_stage: Str) (next: Str) =
    if has(tag + next)(acc)
    then acc
    else Ashes.Collection.Map.setStr(tag + next)(true)(acc)

let frame (tag: Str) (tail: Str) acc (_stage: Str) (next: Str) =
    if has(tag + next + tail)(acc)
    then acc
    else Ashes.Collection.Map.setStr(tag + next + tail)(true)(acc)

let keysOf (table: MapTree(Str, Bool)) =
    Ashes.Collection.Map.foldLeft(given (acc) ->
        given (k) ->
            given (_v) -> acc + k + ",")("")(table)

let single (tag: Str) (stages: MapTree(Str, Str)) =
    (let step = mark(tag)
    in Ashes.Collection.Map.foldLeft(step)(Ashes.Collection.Map.empty)(stages))

let double (tag: Str) (stages: MapTree(Str, Str)) (seed: MapTree(Str, Bool)) =
    (let step = frame(tag)(tag + "z")
    in Ashes.Collection.Map.foldLeft(step)(seed)(stages))

let chosen (n: Int) (tag: Str) (stages: MapTree(Str, Str)) (seed: MapTree(Str, Bool)) =
    (let step =
        if n == 0
        then keep
        else
            if n == 1
            then mark(tag)
            else frame(tag)("y")
    in Ashes.Collection.Map.foldLeft(step)(seed)(stages))

let nested (tag: Str) (stages: MapTree(Str, Str)) =
    (let local (extra: Str) acc (_stage: Str) (next: Str) = Ashes.Collection.Map.setStr(tag + extra + next)(true)(acc)
    in
        let step = local("e")
        in Ashes.Collection.Map.foldLeft(step)(Ashes.Collection.Map.empty)(stages))

let seedOf (key: Str) = Ashes.Collection.Map.setStr(key)(true)(Ashes.Collection.Map.empty)

let recursive go (n: Int) (stages: MapTree(Str, Str)) (acc: Int) =
    if n == 0
    then acc
    else
        let tag = "t" + Ashes.Text.fromInt(n)
        in
            let result =
                tag
                |> seedOf
                |> chosen(n % 3)(tag)(stages)
            in
                go(n - 1)(stages)(acc + Ashes.Text.byteLength(keysOf(result)))

let recursive build (n: Int) (stages: MapTree(Str, Str)) =
    if n == 0
    then stages
    else
        stages
        |> Ashes.Collection.Map.setStr("s" + Ashes.Text.fromInt(n))("f" + Ashes.Text.fromInt(n % 4))
        |> build(n - 1)

let stages = build(6)(Ashes.Collection.Map.empty)

let seed = seedOf("k")

let one =
    stages
    |> single("p")
    |> keysOf

let two =
    seed
    |> double("p")(stages)
    |> keysOf

let local =
    stages
    |> nested("p")
    |> keysOf

Ashes.IO.print(one + "/" + two + "/" + keysOf(seed) + "/" + local + ";" + Ashes.Text.fromInt(go(300)(stages)(0)))
