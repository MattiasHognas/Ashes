// expect: used! 1 12 3893
// The declining helper is used: called once, its result printed before the rest.
// The closure over the iteration's let-bound list travels to the next iteration inside a tuple;
// the last one is called after the loop and 1,000 allocations.
let recursive build (i: Int) acc =
    if i <= 0
    then acc
    else build(i - 1)(Ashes.Text.fromInt(i) :: acc)

let recursive joinAll acc xs =
    match xs with
        | [] -> acc
        | x :: rest -> joinAll(acc + x)(rest)

let recursive go3 (i: Int) (pair: (Int, Unit -> Str)) =
    if i <= 0
    then pair
    else
        let xs = build(i + 1)([])
        in
            go3(i - 1)((i, given (u: Unit) -> joinAll("")(xs)))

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
    go3(4)((0, given (u: Unit) -> "z"))

let total = noise(1000)(0)

match kept with
    | (n, f) -> Ashes.Text.fromInt(n) + " " + f(Unit) + " " + Ashes.Text.fromInt(total) |> Ashes.IO.print
