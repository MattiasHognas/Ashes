// exit: 6
// expect: wb3x1x2x34
// A matched list part of a let-bound constructor is handed to a wrapper and read after 1,000
// further allocations, then Ashes.IO.exit is called: the part is released once, before the exit.
type Box =
    | Box(Str, List(Str))

let recursive build n acc =
    if n == 0
    then acc
    else build(n - 1)("x" + Ashes.Text.fromInt(n) :: acc)

let recursive len xs acc =
    match xs with
        | [] -> acc
        | _ :: rest -> len(rest)(acc + 1)

let recursive join xs acc =
    match xs with
        | [] -> acc
        | x :: rest -> join(rest)(acc + x)

let recursive noise n acc =
    if n == 0
    then acc
    else noise(n - 1)(acc + Ashes.Text.byteLength("n" + Ashes.Text.fromInt(n)))

let wrap (xs: List(Str)) = ("w", xs)

let work (n: Int) =
    (let box =
        []
        |> build(n)
        |> Box("b" + Ashes.Text.fromInt(n))
    in
        let k = n + 1
        in
            match box with
                | Box(name, more) ->
                    let kept = wrap(more)
                    in
                        let spent = noise(1000)(0)
                        in
                            match kept with
                                | (w, items) ->
                                    let _ = Ashes.IO.print(w + name + join(items)("") + Ashes.Text.fromInt(spent - spent + k))
                                    in
                                        0
                                        |> len(more)
                                        |> len(items)
                                        |> Ashes.IO.exit)

work(3)
