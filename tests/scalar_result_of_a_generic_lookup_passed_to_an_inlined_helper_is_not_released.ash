// expect: 8 67305985 134678021
// A call whose callee hands its result over counted answers a plain number where the callee's
// result type is one at this call: `lookup : Str -> List((Str, a)) -> a` read at `a = Int`. Passed
// as an argument of a helper spliced into a loop's successor, the number names no cell, so nothing
// is released behind the helper's body.
import Ashes.Byte
import Ashes.Number.UInt
let putAt offset value bytes =
    value
    |> Ashes.Number.UInt.fromInt
    |> Ashes.Byte.set(bytes)(offset)

let putPair offset value bytes =
    bytes
    |> putAt(offset)(value)
    |> putAt(offset + 1)(value + 1)

let recursive lookup name offsets =
    match offsets with
        | [] -> Ashes.IO.panic("missing " + name)
        | (candidateName, offset) :: rest ->
            if candidateName == name
            then offset
            else lookup(name)(rest)

let recursive go names offsets index bytes =
    match names with
        | [] -> bytes
        | name :: rest ->
            bytes
            |> putPair(index * 2)(lookup(name)(offsets))
            |> go(rest)(offsets)(index + 1)

let build names offsets =
    8
    |> Ashes.Byte.allocate
    |> go(names)(offsets)(0)

let table = build(["a", "b", "c", "d"])([("d", 7), ("c", 5), ("b", 3), ("a", 1)])

Ashes.IO.print(Ashes.Text.fromInt(Ashes.Byte.length(table)) + " " + Ashes.Text.fromInt(0
|> Ashes.Byte.getU32Le(table)
|> Ashes.Number.UInt.toInt) + " " + Ashes.Text.fromInt(4
|> Ashes.Byte.getU32Le(table)
|> Ashes.Number.UInt.toInt))
