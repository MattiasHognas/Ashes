// exit: 4
// expect: x1x2|b4x1x2x3x4
// One arm of a function returns a list part of a let-bound constructor; the other calls the
// function for that part, prints it beside its own and calls Ashes.IO.exit, releasing both first.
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

let recursive work (n: Int) =
    (let box =
        []
        |> build(n)
        |> Box("b" + Ashes.Text.fromInt(n))
    in
        let k = n + 1
        in
            match box with
                | Box(name, more) ->
                    if k > 4
                    then
                        let _ =
                            Ashes.IO.print(join(work(2))("") + "|" + name + join(more)(""))
                        in
                            noise(1000)(0) * 0
                            |> len(more)
                            |> Ashes.IO.exit
                    else more)

work(4)
