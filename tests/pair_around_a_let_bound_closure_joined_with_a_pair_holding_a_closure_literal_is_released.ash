// expect: 9 9 9 9 | 9 9 | 900 | 9 | 9 27 | 13 | 900000 2893
// A pair around a let-bound closure (`let f = counter(3) in (f, "3ab")`) in one arm of a join, and
// a pair holding a closure literal, a pair a named function returned and one a function handed over
// made in the others. The literal's pair stays in the arena, the pair around the counted closure is
// built on the counted heap, and the join of the two was taken as borrowed: the counted pair was
// retained once more by the function returning it, and its own reference stayed behind. An if, a
// match and a nested if, a join read where it stands, pairs kept in a tuple and in a list, carried
// through a loop, and read after further allocations.
let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then acc
    else churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let recursive sumLen (xs: List(Str)) =
    match xs with
        | [] -> 0
        | h :: r -> Ashes.Text.byteLength(h) + sumLen(r)

let counter (n: Int) =
    (let names = churn(n)([])
    in
        given (x: Int) -> x + sumLen(names))

let make (n: Int) = (counter(n), Ashes.Text.fromInt(n) + "ab")

let run f = f(3)

let use p =
    match p with
        | (f, s) -> f(1) + Ashes.Text.byteLength(s) + 2

let join (n: Int) =
    match n % 4 with
        | 0 -> make(3)
        | 1 -> run(make)
        | 2 ->
            let f = counter(3)
            in (f, "3ab")
        | _ ->
            (given (x: Int) -> x + 3, "3ab")

let two c =
    if c
    then
        (given (x: Int) -> x + 3, "3ab")
    else
        let f = counter(3)
        in (f, "3ab")

let nested (n: Int) =
    if n == 0
    then
        (given (x: Int) -> x + n + 3, "3ab")
    else
        let f = counter(3)
        in
            if n == 1
            then (f, "3ab")
            else (f, Ashes.Text.fromInt(n + 1) + "ab")

let inPlace (n: Int) =
    match if n == 0
    then
        (given (x: Int) -> x + 3, "3ab")
    else
        let f = counter(3)
        in (f, "3ab") with
        | (g, s) -> g(1) + Ashes.Text.byteLength(s) + 2

let given2 c p =
    if c
    then p
    else
        let f = counter(3)
        in (f, "3ab")

let recursive collect (n: Int) acc =
    if n == 0
    then acc
    else collect(n - 1)(join(n) :: acc)

let recursive total ps (acc: Int) =
    match ps with
        | [] -> acc
        | p :: rest -> total(rest)(acc + use(p))

let recursive carry (n: Int) p =
    if n == 0
    then use(p)
    else
        n % 2 == 0
        |> two
        |> carry(n - 1)

let recursive loop (n: Int) (acc: Int) =
    if n == 0
    then acc
    else
        loop(n - 1)(acc + use(two(false)))

let list = collect(100)([])

let kept = (two(false), nested(1))

let held = two(false)

let spare =
    []
    |> churn(1000)
    |> sumLen

let show n = Ashes.Text.fromInt(n)

Ashes.IO.print(show(0
|> join
|> use) + " " + show(1
|> join
|> use) + " " + show(2
|> join
|> use) + " " + show(3
|> join
|> use) + " | " + show(1
|> nested
|> use) + " " + show(2
|> nested
|> use) + " | " + show(total(list)(0)) + " | " + show(3
|> make
|> carry(5)) + " | " + show(inPlace(1)) + " " + show(use(given2(true)(held)) + use(given2(false)(held)) + use(held)) + " | " + show(match kept with
    | (a, b) -> use(a) + use(b) - 5) + " | " + show(loop(100000)(0)) + " " + show(spare))
