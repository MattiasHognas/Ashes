// exit: 6
// expect: x1x2x3b3
// A function holding a let-bound constructor whose fresh list field went to an owned slot calls
// Ashes.IO.exit from the arm that matched it: the list is released before the exit.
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
                    let both = more
                    in
                        match both with
                            | [] -> Ashes.IO.exit(1)
                            | first :: rest ->
                                let _ = Ashes.IO.print(first + join(rest)("") + name)
                                in
                                    k
                                    |> len(rest)
                                    |> Ashes.IO.exit)

work(3)
