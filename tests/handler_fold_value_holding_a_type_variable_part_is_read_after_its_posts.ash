// expect: t1:a,b1|t1:a,b1! t2:a,b2|t2:a,b2!
// A generic handler's fold value (a, Str) is copied before its posts are released; the copy shares
// the part of the type variable's type, which no post owns, and the original value is released only
// behind a copy sharing nothing with it. Read after 1,000 further allocations.
capability Ask =
    | ask : Int -> Str

let recursive joinAll (xs: List(Str)) =
    match xs with
        | [] -> ""
        | x :: [] -> x
        | x :: rest -> x + "," + joinAll(rest)

let recursive churn n acc =
    match n with
        | 0 -> acc
        | _ -> churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let run mk k =
    handle let s = Ask.ask(k)
    in (mk(s), s + "!") with
        | Ask.ask(u) ->
            let xs = ["a", "b" + Ashes.Text.fromInt(u)]
            in
                let f =
                    given (s) -> s
                in
                    let r = resume("t" + Ashes.Text.fromInt(u) + ":" + joinAll(xs))
                    in f(r)

let one =
    run(given (s) -> [s + "|", s])(1)

let two =
    run(given (s) -> [s + "|", s])(2)

let noise = churn(1000)([])

match (one, two) with
    | ((a :: _, x), (b :: _, y)) -> Ashes.IO.print(a + x + " " + b + y)
    | _ -> Ashes.IO.print("bad")
