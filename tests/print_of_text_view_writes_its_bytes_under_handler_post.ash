// expect: x
// Printing a string that is still a zero-copy view (the head Ashes.Text.unconsText splits off in the
// arena) writes the view's bytes. The unused handler with a one-shot post keeps the whole program out
// of general reference counting, where the Error's string stays a view instead of being copied.
capability Probe =
    | get : Unit -> Str

let probeHandle (n: Int) =
    handle perform Probe.get(Unit) + Ashes.Text.fromInt(n) with
        | Probe.get(u) ->
            let x = resume("t")
            in x + "!"

let parseValue (text: Str) =
    match Ashes.Text.unconsText(text) with
        | None -> Error("end")
        | Some((h, rest)) ->
            if h == "["
            then Ok(rest)
            else Error(h)

match parseValue("x") with
    | Ok(rest) -> Ashes.IO.print(rest)
    | Error(error) -> Ashes.IO.print(error)
