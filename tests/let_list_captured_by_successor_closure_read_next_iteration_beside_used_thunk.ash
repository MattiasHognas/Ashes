// expect: used! 1 3893
// The declining helper is used: called once, its result printed before the rest.
// A closure handed to the next iteration captures the iteration's let-bound counted list. The
// closure is reference-counted and takes the list over, so the back edge's release of the let
// no longer frees what the next iteration's call of the closure reads (it crashed before).
let recursive build (i: Int) acc =
    if i <= 0
    then acc
    else build(i - 1)(Ashes.Text.fromInt(i) :: acc)

let recursive joinAll acc xs =
    match xs with
        | [] -> acc
        | x :: rest -> joinAll(acc + x)(rest)

let recursive go1 (i: Int) (a: Unit -> Str) =
    if i <= 0
    then a
    else
        let xs = build(i)([])
        in
            go1(i - 1)(given (u: Unit) -> joinAll("")(xs))

let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let shownThunk = Ashes.IO.write(usedThunk(0) + " ")

let recursive noise (n: Int) (acc: Int) =
    if n == 0
    then acc
    else noise(n - 1)(acc + Ashes.Text.byteLength("n" + Ashes.Text.fromInt(n)))

let kept =
    go1(4)(given (u: Unit) -> "z")

let total = noise(1000)(0)

kept(Unit) + " " + Ashes.Text.fromInt(total) |> Ashes.IO.print
