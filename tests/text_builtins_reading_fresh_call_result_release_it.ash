// Text builtins reading a text a call just produced on the reference-counted heap release it:
// the case-mapping copies and the parse each leave the text with no owner.
// expect: 7X 7x 7 684
import Ashes.IO
import Ashes.Text
let recursive skip text =
    match Ashes.Text.unconsText(text) with
        | None -> ""
        | Some((h, t)) ->
            if h == " "
            then skip(t)
            else text

let fresh n = skip(Ashes.Text.fromInt(n) + "x")

let parsed text =
    match Ashes.Text.parseInt(text) with
        | Ok(n) -> n
        | Error(_) -> 1

let recursive go i acc =
    if i <= 0
    then acc
    else
        go(i - 1)(acc + Ashes.Text.byteLength(i
        |> fresh
        |> Ashes.Text.asciiUpper) + Ashes.Text.byteLength(i
        |> fresh
        |> Ashes.Text.asciiLower) + parsed(fresh(i)))

let upper =
    7
    |> fresh
    |> Ashes.Text.asciiUpper

let lower =
    7
    |> fresh
    |> Ashes.Text.asciiLower

let number =
    7
    |> Ashes.Text.fromInt
    |> skip
    |> parsed

Ashes.IO.print(upper + " " + lower + " " + Ashes.Text.fromInt(number) + " " + Ashes.Text.fromInt(go(100)(0)))
