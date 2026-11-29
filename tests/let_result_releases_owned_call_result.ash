// expect: 5 6
// `let?` over a call returning its Result owned on the reference-counted heap releases that Result (and the
// string it holds) once the body is done with the bound value.
let recursive find n dir =
    if n == 0
    then
        if dir == "ab"
        then Error("none")
        else Ok(dir)
    else find(n - 1)(dir + "x")

let lengthOf (start: Str) (steps: Int) =
    (let? root = find(steps)(start)
    in
        root
        |> Ashes.Text.byteLength
        |> Ok)

let show result =
    match result with
        | Ok(n) -> Ashes.Text.fromInt(n)
        | Error(message) -> message

Ashes.IO.print(show(lengthOf("ab")(3)) + " " + show(lengthOf("abc")(3)))
