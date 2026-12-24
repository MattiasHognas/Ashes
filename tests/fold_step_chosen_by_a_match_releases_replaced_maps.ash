// expect: f0,f1,f2,f3,k,/k,s1,s2,s3,s4,s5,s6,/k,;pf0,pf1,pf2,pf3,/s1p,s2p,s3p,s4p,s5p,s6p,;4392
// A fold's step a `let` chooses by a `match`, between top-level functions and between local ones that
// capture a value: every arm hands the accumulator over, so the start map is handed over and each map
// the step replaces is released, in a loop over texts that differ in every round as well.
import Ashes.Collection.Map.MapTree
type Mode =
    | Next(Int)
    | Stage(Str)
    | Neither

let has (key: Str) (table: MapTree(Str, Bool)) =
    match Ashes.Collection.Map.getStr(key)(table) with
        | Some(_) -> true
        | None -> false

let keep acc (_stage: Str) (next: Str) =
    if has(next)(acc)
    then acc
    else Ashes.Collection.Map.setStr(next)(true)(acc)

let always acc (stage: Str) (_next: Str) = Ashes.Collection.Map.setStr(stage)(false)(acc)

let drop acc (_stage: Str) (_next: Str) = acc

let keysOf (table: MapTree(Str, Bool)) =
    Ashes.Collection.Map.foldLeft(given (acc) ->
        given (k) ->
            given (_v) -> acc + k + ",")("")(table)

let chosen (mode: Mode) (stages: MapTree(Str, Str)) (seed: MapTree(Str, Bool)) =
    (let step =
        match mode with
            | Next(_) -> keep
            | Stage(_) -> always
            | Neither -> drop
    in Ashes.Collection.Map.foldLeft(step)(seed)(stages))

let capturing (mode: Mode) (prefix: Str) (stages: MapTree(Str, Str)) =
    (let near acc (_stage: Str) (next: Str) = Ashes.Collection.Map.setStr(prefix + next)(true)(acc)
    in
        let far acc (stage: Str) (_next: Str) = Ashes.Collection.Map.setStr(stage + prefix)(true)(acc)
        in
            let step =
                match mode with
                    | Stage(_) -> far
                    | _ -> near
            in Ashes.Collection.Map.foldLeft(step)(Ashes.Collection.Map.empty)(stages))

let seedOf (key: Str) = Ashes.Collection.Map.setStr(key)(true)(Ashes.Collection.Map.empty)

let modeOf (n: Int) =
    if n % 3 == 0
    then Next(n)
    else
        if n % 3 == 1
        then Stage("x")
        else Neither

let recursive go (n: Int) (stages: MapTree(Str, Str)) (acc: Int) =
    if n == 0
    then acc
    else
        let result =
            "k" + Ashes.Text.fromInt(n)
            |> seedOf
            |> chosen(modeOf(n))(stages)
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

let first =
    "k"
    |> seedOf
    |> chosen(Next(1))(stages)
    |> keysOf

let second =
    "k"
    |> seedOf
    |> chosen(Stage("q"))(stages)
    |> keysOf

let third =
    "k"
    |> seedOf
    |> chosen(Neither)(stages)
    |> keysOf

let captured =
    keysOf(capturing(Neither)("p")(stages)) + "/" + keysOf(capturing(Stage("s"))("p")(stages))

Ashes.IO.print(first + "/" + second + "/" + third + ";" + captured + ";" + Ashes.Text.fromInt(go(300)(stages)(0)))
