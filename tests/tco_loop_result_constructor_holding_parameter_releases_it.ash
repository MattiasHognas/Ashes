// expect: 42!|42/x/x!
// A loop whose exit wraps its string parameter in an arena `Ok`: the parameter is placed on the
// reference-counted heap after the exit was lowered, and the exit cell holds a copy of it, so the
// parameter is released at the exit.
let inspect (start: Str) (steps: Int) =
    (let recursive climb directory count =
        if count <= 0
        then Ok(directory)
        else climb(directory + "/x")(count - 1)
    in
        let? root = climb(start)(steps)
        in Ok(root + "!"))

let show result =
    match result with
        | Error(_) -> "e"
        | Ok(text) -> text

Ashes.IO.print(show(inspect(Ashes.Text.fromInt(42))(0)) + "|" + show(inspect(Ashes.Text.fromInt(42))(2)))
