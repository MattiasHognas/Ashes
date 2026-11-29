// expect: 692
// An await-free task over a string the enclosing let owns: the task's result is copied into the
// arena before the let releases the string, instead of keeping a pointer into the released block.
// Compiled with ASHES_RC_POISON=1 the old code read the released bytes and crashed.
let build n = Ashes.Text.fromInt(n) + "-tail"

let runOnce n =
    (let text = build(n)
    in async(text))

let recursive drain i acc =
    if i <= 0
    then acc
    else
        match i
        |> runOnce
        |> Ashes.Task.run with
            | Ok(t) -> drain(i - 1)(acc + Ashes.Text.length(t))
            | Error(_e) -> -1

0
|> drain(100)
|> Ashes.Text.fromInt
|> Ashes.IO.print
