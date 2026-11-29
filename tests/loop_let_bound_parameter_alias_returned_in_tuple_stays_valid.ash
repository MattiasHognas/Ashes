// expect: 320
// A loop names its list parameter through a let binding, hands the binding on to itself
// unchanged on one edge, and returns it inside a tuple on another: the binding is read as more
// than the parameter handed on, so the parameter stays where the tuple can borrow it.
let check (x: Int) (done: List(Str)) = (x > 50, "n" + Ashes.Text.fromInt(x) :: done)

let recursive anyS (xs: List(Int)) (doneIn: List(Str)) =
    (let done = doneIn
    in
        match xs with
            | [] -> (false, done)
            | x :: rest ->
                if x > 1000
                then anyS(x - 1000 :: rest)(done)
                else
                    match check(x)(done) with
                        | (true, s) -> (true, s)
                        | (false, s) -> anyS(rest)(s))

let recursive count (xs: List(Str)) (n: Int) =
    match xs with
        | [] -> n
        | _ :: rest -> count(rest)(n + 1)

let recursive loop (n: Int) (acc: Int) =
    if n == 0
    then acc
    else
        match anyS([1, 2002, 3, n * 20])([]) with
            | (true, names) -> loop(n - 1)(acc + count(names)(0) + 100)
            | (false, names) -> loop(n - 1)(acc + count(names)(0))

0
|> loop(5)
|> Ashes.Text.fromInt
|> Ashes.IO.print
