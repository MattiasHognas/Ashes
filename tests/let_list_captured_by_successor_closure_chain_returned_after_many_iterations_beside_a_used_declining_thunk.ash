// expect: 90000 used!
// A chain of closures handed to the next iteration, each over the previous closure and the
// iteration's let-bound list, returned by the loop after 30,000 iterations: every closure stays in
// the arena with an arena copy of its list, and the list itself is released at the back edge.
// A chain of 150,000 is only built and released: calling one nests a frame of the program for each link.
let recursive build (i: Int) acc =
    if i <= 0
    then acc
    else build(i - 1)(Ashes.Text.fromInt(i) :: acc)

let recursive joinAll acc xs =
    match xs with
        | [] -> acc
        | x :: rest -> joinAll(acc + x)(rest)

let recursive go6 (i: Int) (a: Unit -> Int) =
    if i <= 0
    then a
    else
        let xs = build(3)([])
        in
            go6(i - 1)(given (u: Unit) ->
                a(u) + Ashes.Text.byteLength(joinAll("")(xs)))

let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let unread =
    go6(150000)(given (u: Unit) -> 0)

let kept =
    go6(30000)(given (u: Unit) -> 0)

Ashes.IO.print(Ashes.Text.fromInt(kept(Unit)) + " " + usedThunk(Unit))
