// Parsing a text a call just produced on the reference-counted heap releases that text.
// expect: 4200 -1
import Ashes.IO
import Ashes.Text
let recursive trimStart text =
    match Ashes.Text.unconsText(text) with
        | None -> ""
        | Some((h, t)) ->
            if h == " "
            then trimStart(t)
            else text

let parse text =
    match text
    |> trimStart
    |> Ashes.Text.parseInt with
        | Ok(n) -> n
        | Error(_) -> -1

let recursive drain i acc =
    if i <= 0
    then acc
    else
        drain(i - 1)(acc + parse(Ashes.Text.fromInt(42)))

Ashes.IO.print(Ashes.Text.fromInt(drain(100)(0)) + " " + Ashes.Text.fromInt(parse("  x")))
