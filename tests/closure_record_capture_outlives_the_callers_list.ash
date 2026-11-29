// expect: a5 292
// A record's closure captures a string parameter that is the head of a list the caller releases
// right after the call; the closure owns its own reference, so reading it later sees the string.
type Box =
    | reader: Int -> Str

let box (s: Str) =
    Box(reader = given (u: Int) -> s)

let recursive spin i acc =
    if i <= 0
    then acc
    else spin(i - 1)(acc + Ashes.Text.byteLength("x" + Ashes.Text.fromInt(i)))

let make (n: Int) =
    (let parts = ["a" + Ashes.Text.fromInt(n), "b"]
    in
        match parts with
            | [] -> box("none")
            | head :: _ -> box(head))

let b = make(5)

let noise = spin(100)(0)

match b with
    | Box { reader = reader } -> Ashes.IO.print(reader(0) + " " + Ashes.Text.fromInt(noise))
