// expect: used! |zz|1234512345|12341234|12312312 3893
// The declining helper is used: called once, its result printed before the rest.
// Each iteration hands the previous iteration's closure (over that iteration's let-bound list) to a
// callee that calls it twice, and a new closure over its own list to the next iteration.
let recursive build (i: Int) acc =
    if i <= 0
    then acc
    else build(i - 1)(Ashes.Text.fromInt(i) :: acc)

let recursive joinAll acc xs =
    match xs with
        | [] -> acc
        | x :: rest -> joinAll(acc + x)(rest)

let callTwice (f: Unit -> Str) (prefix: Str) = prefix + f(Unit) + f(Unit)

let recursive go5 (i: Int) (a: Unit -> Str) (out: Str) =
    if i <= 0
    then out + a(Unit)
    else
        let xs = build(i + 1)([])
        in
            out + "|"
            |> callTwice(a)
            |> go5(i - 1)(given (u: Unit) -> joinAll("")(xs))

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
    go5(4)(given (u: Unit) -> "z")("")

let total = noise(1000)(0)

kept + " " + Ashes.Text.fromInt(total) |> Ashes.IO.print
