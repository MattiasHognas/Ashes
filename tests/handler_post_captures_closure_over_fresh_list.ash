// expect: t1:a,b1 t2:a,b2
// A post captures a closure that captures a fresh list of strings.
capability Ask =
    | ask : Int -> Str

let recursive joinAll (xs: List(Str)) =
    match xs with
        | [] -> ""
        | x :: [] -> x
        | x :: rest -> x + "," + joinAll(rest)

let run (k: Int) =
    handle Ask.ask(k) with
        | Ask.ask(u) ->
            let xs = ["a", "b" + Ashes.Text.fromInt(u)]
            in
                let f =
                    given (s) -> s + ":" + joinAll(xs)
                in
                    let r = resume("t" + Ashes.Text.fromInt(u))
                    in f(r)

Ashes.IO.print(run(1) + " " + run(2))
