// A view of a text produced in place (`Ashes.Byte.fromText(build(n))`) as a function result, a
// tuple field and the value of a `let` behind another `let`: the view is read after the scope that
// produced the text has ended and after 1,000 further allocations.
// expect: 6 55-tail 7 12 12-tail
import Ashes.IO
import Ashes.Text
import Ashes.Byte
let build n = Ashes.Text.fromInt(n) + "-tail"

let recursive fill (i: Int) (acc: List(Str)) =
    if i >= 1000
    then acc
    else fill(i + 1)("fill" + Ashes.Text.fromInt(i) :: acc)

let recursive count (xs: List(Str)) (n: Int) =
    match xs with
        | [] -> n
        | _ :: rest -> count(rest)(n + 1)

let noise (k: Int) =
    count(fill(k)([]))(0) - 1000 + k

let viaResult (n: Int) =
    n
    |> build
    |> Ashes.Byte.fromText

let viaField (n: Int) =
    (n, n
    |> build
    |> Ashes.Byte.fromText)

let viaLetValue (n: Int) =
    (let t = build(n)
    in
        let raw =
            n + 1
            |> build
            |> Ashes.Byte.fromText
        in Ashes.Text.byteLength(t) + Ashes.Byte.length(raw) + noise(0))

let viaNamed (n: Int) =
    (let s = Ashes.Text.trim(build(n) + "  ")
    in Ashes.Byte.fromText(s))

let textOf raw =
    raw
    |> Ashes.Byte.length
    |> Ashes.Byte.subText(raw)(0)

let a = viaResult(4)

let b =
    match viaField(55) with
        | (_n, raw) -> raw

let c = viaNamed(12)

let d = noise(0)

Ashes.IO.print(Ashes.Text.fromInt(Ashes.Byte.length(a) + d) + " " + textOf(b) + " " + Ashes.Text.fromInt(Ashes.Byte.length(viaResult(77)) + noise(0)) + " " + Ashes.Text.fromInt(viaLetValue(4)) + " " + textOf(c))
