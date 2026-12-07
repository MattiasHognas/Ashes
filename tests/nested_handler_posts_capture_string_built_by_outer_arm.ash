// expect: [x-2]<outer-2> [x-1]<outer-1>
// Two nested handles each leave a post: the inner post captures a string the outer arm built
// before resuming, and the outer post captures the same string.
capability Outer =
    | outer : Int -> Str

capability Inner =
    | inner : Str -> Str

let innerRun (w: Str) =
    handle Inner.inner("x") with
        | Inner.inner(q) ->
            let x = resume(q + "-" + w)
            in "[" + x + "]"

let run (k: Int) =
    handle Outer.outer(k) with
        | Outer.outer(u) ->
            let w = Ashes.Text.fromInt(u)
            in
                let r =
                    w
                    |> innerRun
                    |> resume
                in r + "<outer-" + w + ">"

let recursive loop (k: Int) (acc: Str) =
    if k == 0
    then acc
    else loop(k - 1)(acc + run(k) + " ")

""
|> loop(2)
|> Ashes.IO.print
