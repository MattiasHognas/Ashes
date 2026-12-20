// exit: 7
// expect: 999 x1 x5 x1
// `Ashes.IO.exit` reached on one path of a match releases the function's values on that path only:
// the other path reads the same values after the match, a thousand calls in a row, before a last
// call takes the exit.
let recursive build n acc =
    if n == 0
    then acc
    else build(n - 1)("x" + Ashes.Text.fromInt(n) :: acc)

let recursive len xs acc =
    match xs with
        | [] -> acc
        | _ :: rest -> len(rest)(acc + 1)

let headOf (items: List(Str)) =
    match items with
        | [] -> "none"
        | head :: _ -> head

let step (i: Int) =
    (let items = build(5)([])
    in
        let last =
            match items with
                | [] -> "none"
                | _ :: rest ->
                    if i == 999
                    then
                        let _ =
                            Ashes.IO.print(Ashes.Text.fromInt(i) + " " + headOf(items) + " x" + Ashes.Text.fromInt(len(items)(0)) + " " + headOf(items))
                        in Ashes.IO.exit(7)
                    else headOf(rest)
        in
            last
            |> Ashes.Text.byteLength
            |> len(items))

let recursive run (i: Int) (acc: Int) =
    if i > 999
    then acc
    else run(i + 1)(acc + step(i))

run(0)(0)
