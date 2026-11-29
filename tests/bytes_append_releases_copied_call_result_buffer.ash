// expect: 21 21 40
// Ashes.Byte.appendByte and Ashes.Byte.append copy their operands into a buffer of their own, so a buffer
// a call just produced on the reference-counted heap (a loop's accumulated result) is released once
// copied, inside a function and at the top level alike.
import Ashes.Byte as bytes
import Ashes.Number.UInt as uint
let recursive buildRun value count acc =
    if count <= 0
    then acc
    else
        value
        |> uint.fromInt
        |> bytes.appendByte(acc)
        |> buildRun(value)(count - 1)

let run (value: Int) =
    Unit
    |> bytes.empty
    |> buildRun(value)(20)

let inner (u: Int) =
    59
    |> uint.fromInt
    |> bytes.appendByte(run(65))
    |> bytes.length

let top =
    59
    |> uint.fromInt
    |> bytes.appendByte(run(66))
    |> bytes.length

let joined =
    68
    |> run
    |> bytes.append(run(67))
    |> bytes.length

Ashes.IO.print(Ashes.Text.fromInt(inner(0)) + " " + Ashes.Text.fromInt(top) + " " + Ashes.Text.fromInt(joined))
