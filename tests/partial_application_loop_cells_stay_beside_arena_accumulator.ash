// expect: 15
// A loop conses onto its accumulator parameter, reached through a partial application completed
// with a fresh arena `Nil`: its cells stay in the arena beside that `Nil` instead of going to the
// reference-counted heap pointing at it, and the list read after the building function returned
// and another loop allocated more is intact.
type L =
    | Nil
    | Cons(Int, L)

let recursive build n acc =
    if n <= 0
    then acc
    else
        acc
        |> Cons(n)
        |> build(n - 1)

let recursive sumL xs =
    match xs with
        | Nil -> 0
        | Cons(h, t) -> h + sumL(t)

let recursive noise n acc =
    if n == 0
    then acc
    else
        acc
        |> Cons(n * 7)
        |> noise(n - 1)

let make (k: Int) =
    (let g = build(k)
    in g(Nil))

let lst = make(5)

let junk =
    Nil
    |> noise(1000)
    |> sumL

sumL(lst) + junk - junk
|> Ashes.Text.fromInt
|> Ashes.IO.print
