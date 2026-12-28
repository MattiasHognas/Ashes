// expect: 1200
// A counted text made by a call is passed straight to a capability operation (`Trace.note(tx(i))`)
// whose arm leaves a post that appends the message after the resumed work: the arm borrows the
// text, the post keeps a reference of its own, and the perform site releases the call's result,
// over 100 handled rounds of five performs.
capability Trace =
    | note : Str -> Unit

let tx i = "t" + Ashes.Text.fromInt(i)

let recursive loop i n (st: Str) acc =
    if i == n
    then acc + Ashes.Text.byteLength(st)
    else
        let _ =
            i
            |> tx
            |> Trace.note
        in loop(i + 1)(n)(st)(acc + Ashes.Text.byteLength(st))

let work =
    given (u) ->
        0
        |> loop(0)(5)(tx(700))
        |> Ashes.Text.fromInt

let recursive rounds i acc =
    if i == 100
    then acc
    else
        rounds(i + 1)(acc + Ashes.Text.byteLength(handle work(Unit) with
            | Trace.note(msg) ->
                match resume(Unit) with
                    | r -> r + msg
            | return(r) -> r))

0
|> rounds(0)
|> Ashes.Text.fromInt
|> Ashes.IO.print
