// expect: 218 8218 10 150 0 1 3 133333 0 1 3 651868 150 8 2000
let num (n: Int) = Ashes.Text.fromInt(n)

let recursive lastFn best (fs: List(Int -> Str)) =
    match fs with
        | [] -> best
        | f :: tail -> lastFn(f)(tail)

let made n =
    lastFn(given (k: Int) -> "z")([given (k: Int) -> num(k + n)])

let choose a b (n: Int) =
    match [a, b] with
        | x :: y :: _ ->
            if n == 0
            then x
            else
                if n == 1
                then b
                else
                    given (k: Int) -> y(k) + a(k)
        | _ -> a

let within n which =
    (let first = made(n)
    in
        let second = made(n + 1)
        in choose(first)(second)(which))

let recursive keep n acc =
    if n == 0
    then acc
    else keep(n - 1)(within(n)(n - n / 3 * 3) :: acc)

let recursive lengths fs acc =
    match fs with
        | [] -> acc
        | f :: tail ->
            lengths(tail)(acc + Ashes.Text.byteLength(f(1)))

let recursive run f n acc =
    if n == 0
    then acc
    else
        run(f)(n - 1)(acc + Ashes.Text.byteLength(choose(f)(f)(n - n / 3 * 3)(1)))

let recursive own n acc =
    if n == 0
    then acc
    else
        let first = made(n)
        in
            let second = made(n + 1)
            in
                own(n - 1)(acc + Ashes.Text.byteLength(choose(first)(second)(n - n / 3 * 3)(1)))

let recursive ownKept n acc =
    if n == 0
    then acc
    else
        let first = made(n)
        in
            let second = made(n + 1)
            in ownKept(n - 1)(choose(first)(second)(n - n / 3 * 3) :: acc)

let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)("c" + num(n) :: acc)

let base = made(7)

let other = made(20)

let both = choose(base)(other)(2)

let again = choose(both)(base)(2)

let picked = [choose(base)(other)(0), choose(base)(other)(1), both, again]

let kept = keep(60)([])

let noise =
    []
    |> churn(2000)
    |> Ashes.Collection.List.length

let line =
    both(1) + " " + again(1) + " " + num(lengths(picked)(0)) + " " + num(lengths(kept)(0)) + " " + num(run(base)(0)(0)) + " " + num(run(base)(1)(0)) + " " + num(run(base)(2)(0)) + " " + num(run(base)(100000)(0)) + " " + num(own(0)(0)) + " " + num(own(1)(0)) + " " + num(own(2)(0)) + " " + num(own(100000)(0)) + " " + num(lengths(ownKept(60)([]))(0)) + " " + base(1) + " " + num(noise)

Ashes.IO.print(line)
