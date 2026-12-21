// expect: used! z/1234/123/12/1 3893
// The declining helper is used: called once, its result printed before the rest.
// The closure handed to the next iteration captures the previous closure beside the iteration's
// let-bound list, so it stays in the arena; it holds an arena copy of the list, and the list is
// released at the back edge without freeing what the next iteration's call of the closure reads.
let recursive build (i: Int) acc =
    if i <= 0
    then acc
    else build(i - 1)(Ashes.Text.fromInt(i) :: acc)

let recursive joinAll acc xs =
    match xs with
        | [] -> acc
        | x :: rest -> joinAll(acc + x)(rest)

let recursive go6 (i: Int) (a: Unit -> Str) =
    if i <= 0
    then a
    else
        let xs = build(i)([])
        in
            go6(i - 1)(given (u: Unit) -> joinAll(a(u) + "/")(xs))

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
    go6(4)(given (u: Unit) -> "z")

let total = noise(1000)(0)

kept(Unit) + " " + Ashes.Text.fromInt(total) |> Ashes.IO.print
