// expect: item-3/1:3 item-2/1:2 item-1/1:1
// A post captures an operation argument that is a field of a fresh record the performer releases
// right after performing; the post reads it after a thousand further allocations.
capability Note =
    | note : Str -> Unit

type Box =
    | Box(Str, Int)

let recursive churn (n: Int) (acc: Str) =
    if n == 0
    then
        acc
        |> Ashes.Text.byteLength
        |> Ashes.Text.fromInt
    else
        n
        |> Ashes.Text.fromInt
        |> churn(n - 1)

let send (k: Int) =
    match Box("item-" + Ashes.Text.fromInt(k))(k) with
        | Box(s, n) ->
            let _ = Note.note(s)
            in n

let run (k: Int) =
    handle let n = send(k)
    in (churn(1000)(""), n) with
        | Note.note(s) ->
            let r = resume(Unit)
            in
                match r with
                    | (text, n) -> (s + "/" + text, n)

let show (p: (Str, Int)) =
    match p with
        | (text, n) -> text + ":" + Ashes.Text.fromInt(n) + " "

let recursive loop (k: Int) (acc: Str) =
    if k == 0
    then acc
    else
        loop(k - 1)(acc + show(run(k)))

""
|> loop(3)
|> Ashes.IO.print
