// expect: q16q28 60 0 12 24 12000 q16q28
// A top-level list of partly applied functions, bound out of nested lets, is read by a curried
// function whose second stage captures it. Each full call builds and releases one such stage: the
// list outlives them all, after 0, 1, 2 and 1,000 rounds, is read again at the end, and is released
// once. A second list is captured by a function that is never called.
type Rt =
    | cmpFn: Int
    | width: Int

let rtOf (runtime: Maybe(Rt)) =
    match runtime with
        | Some(defined) -> defined
        | None -> Ashes.IO.panic("no runtime")

let emitAdd (prefix: Str) (runtime: Rt) value = prefix + Ashes.Text.fromInt(runtime.cmpFn + value + runtime.width)

let g u =
    Some(Rt(cmpFn = u, width = u + 1))
    |> rtOf
    |> emitAdd("q" + Ashes.Text.fromInt(u))

let fs =
    (let a = g(1)
    in
        let b = g(2)
        in [a, b])

let unread =
    (let a = g(3)
    in [a, a])

let recursive callAll (xs: List(Int -> Str)) (acc: Str) =
    match xs with
        | [] -> acc
        | f :: rest -> callAll(rest)(acc + f(3))

let recursive loop (i: Int) (acc: Int) =
    if i == 0
    then acc
    else
        loop(i - 1)(acc + Ashes.Text.byteLength(callAll(fs)("")) * 2)

let recursive never (i: Int) (acc: Str) =
    if i == 0
    then acc
    else
        acc
        |> callAll(unread)
        |> never(i - 1)

let times n =
    0
    |> loop(n)
    |> Ashes.Text.fromInt

let first = callAll(fs)("")

Ashes.IO.print(first + " " + times(5) + " " + times(0) + " " + times(1) + " " + times(2) + " " + times(1000) + " " + callAll(fs)(""))
