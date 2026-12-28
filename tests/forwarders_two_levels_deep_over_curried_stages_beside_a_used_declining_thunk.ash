// expect: a123123412!2893c123 5
// A forwarder of a forwarder of a curried stage, and a thunk over them: every forwarder's closure takes
// the result-ownership bits of the closure it forwards and is only ever called.
// The declining helper is used: its result is printed after the rest.
let suffix (s: Str) =
    given (t: Str) -> t + s

let keepS (s: Str) =
    given (_t: Str) -> s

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

let fresh (n: Int) =
    []
    |> build(n)
    |> joinAll("")

let thunk f x =
    given (_u) -> f(x)

let fwd f =
    given (x) -> f(x)

let g =
    3
    |> fresh
    |> suffix
    |> fwd
    |> fwd

let h =
    4
    |> fresh
    |> keepS
    |> fwd
    |> fwd

let r = g("a") + h("b")

let count = noise(1000)

let t =
    2
    |> fresh
    |> thunk("!"
    |> suffix
    |> fwd
    |> fwd)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let usedLength =
    Unit
    |> usedThunk
    |> Ashes.Text.byteLength

Ashes.IO.print(r + t(Unit) + Ashes.Text.fromInt(count) + g("c") + " " + Ashes.Text.fromInt(usedLength))
