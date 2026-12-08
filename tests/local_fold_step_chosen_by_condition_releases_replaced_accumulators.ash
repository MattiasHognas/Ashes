// expect: f0,f1,f10,f11,f12,f13,f14,f15,f2,f3,f4,f5,f6,f7,f8,f9,k7, k8, 0
// A Map.foldLeft step a `let` chooses by a condition between two local closures that both hand the
// accumulator over: the start map, a field of a fresh record, is handed over in the owned mode, so
// each accumulator the step replaces is released, and the result is read after further allocations.
import Ashes.Collection.Map.MapTree
type Holder =
    | seed: MapTree(Str, Bool)
    | tag: Str

let has (key: Str) (table: MapTree(Str, Bool)) =
    match Ashes.Collection.Map.getStr(key)(table) with
        | Some(_) -> true
        | None -> false

let fresh (n: Int) = Holder(seed = Ashes.Collection.Map.setStr("k" + Ashes.Text.fromInt(n))(true)(Ashes.Collection.Map.empty), tag = "t" + Ashes.Text.fromInt(n))

let chosen (flip: Bool) (n: Int) (stages: MapTree(Str, Str)) =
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
                let h = fresh(n)
                in Ashes.Collection.Map.foldLeft(step)(h.seed)(stages))

let recursive build (n: Int) (stages: MapTree(Str, Str)) =
    if n == 0
    then stages
    else
        stages
        |> Ashes.Collection.Map.setStr("s" + Ashes.Text.fromInt(n))("f" + Ashes.Text.fromInt(n % 16))
        |> build(n - 1)

let recursive churn (n: Int) (acc: Int) =
    if n == 0
    then acc
    else churn(n - 1)(acc + Ashes.Text.byteLength(Ashes.Text.fromInt(n) + "xy"))

let stages = build(40)(Ashes.Collection.Map.empty)

let kept = chosen(true)(7)(stages)

let other = chosen(false)(8)(stages)

let noise = churn(1000)(0)

let keys =
    Ashes.Collection.Map.foldLeft(given (acc) ->
        given (k) ->
            given (_v) -> acc + k + ",")("")(kept)

let otherKeys =
    Ashes.Collection.Map.foldLeft(given (acc) ->
        given (k) ->
            given (_v) -> acc + k + ",")("")(other)

Ashes.IO.print(keys + " " + otherKeys + " " + Ashes.Text.fromInt(noise % 7))
