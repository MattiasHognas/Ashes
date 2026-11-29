// expect: 320
// A mutually recursive pair runs as one dispatch loop that binds each member's parameter to its
// shared slot. One member hands its list parameter on to the other unchanged, and both return it
// inside a tuple: the parameter stays where the tuples can borrow it, and every list read after
// the loop returns is intact.
let recursive check (x: Int) (done: List(Str)) =
    if x > 1000
    then anyS([x - 1000])(done)
    else (x > 50, "n" + Ashes.Text.fromInt(x) :: done)
and anyS (xs: List(Int)) (done: List(Str)) =
    match xs with
        | [] -> (false, done)
        | x :: rest ->
            match check(x)(done) with
                | (true, s) -> (true, s)
                | (false, s) -> anyS(rest)(s)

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
