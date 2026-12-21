// expect: used! 12. 3893
// The declining helper is used: called once, its result printed before the rest.
// The closure over the iteration's let-bound list is handed to a callee that wraps it in a closure
// of its own, which becomes the next iteration's parameter.
let recursive build (i: Int) acc =
    if i <= 0
    then acc
    else build(i - 1)(Ashes.Text.fromInt(i) :: acc)

let recursive joinAll acc xs =
    match xs with
        | [] -> acc
        | x :: rest -> joinAll(acc + x)(rest)

let wrap (f: Unit -> Str) =
    given (u: Unit) -> f(u) + "."

let recursive go4 (i: Int) (a: Unit -> Str) =
    if i <= 0
    then a
    else
        let xs = build(i + 1)([])
        in
            (given (u: Unit) -> joinAll("")(xs))
            |> wrap
            |> go4(i - 1)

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
    go4(4)(given (u: Unit) -> "z")

let total = noise(1000)(0)

kept(Unit) + " " + Ashes.Text.fromInt(total) |> Ashes.IO.print
