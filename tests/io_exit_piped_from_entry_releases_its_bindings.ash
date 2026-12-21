// exit: 4
// expect: ran 3 n1
// The compiler's own entry shape, `args |> run |> Ashes.IO.exit`: the exit code is computed first,
// then the top-level bindings still owned are released before the process exits.
let recursive build n acc =
    if n == 0
    then acc
    else build(n - 1)("n" + Ashes.Text.fromInt(n) :: acc)

let names = build(3)([])

let recursive count (items: List(Str)) (acc: Int) =
    match items with
        | [] -> acc
        | _ :: rest -> count(rest)(acc + 1)

let run (args: List(Str)) =
    (let n =
        0
        |> count(args)
        |> count(names)
    in
        let first =
            match names with
                | [] -> "none"
                | head :: _ -> head
        in
            let _ = Ashes.IO.print("ran " + Ashes.Text.fromInt(n) + " " + first)
            in n + 1)

Ashes.IO.args
|> run
|> Ashes.IO.exit
