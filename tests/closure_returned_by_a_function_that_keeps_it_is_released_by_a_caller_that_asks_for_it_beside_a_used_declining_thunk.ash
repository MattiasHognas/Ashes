// expect: used! 500000 0 5 12 8414 22 | 500000 0 5 12 8414 22 1000
// A function returns a closure it goes on holding, so the caller gets a reference of its own. A caller
// that calls it as a value learns that by asking, one that names it from the function itself: both
// release that reference once, and the holder keeps its own. Loops of 0, 1, 2 and 100,000 iterations
// keep every closure in a list, called twice after 1,000 further allocations.
// Beside a used declining thunk: the thunk is only called, never stored.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let recursive build (n: Int) (acc: List(Str)) =
    if n == 0
    then acc
    else build(n - 1)("j" + Ashes.Text.fromInt(n) :: acc)

let recursive lengths (xs: List(Str)) (acc: Int) =
    match xs with
        | [] -> acc
        | x :: rest -> lengths(rest)(acc + Ashes.Text.byteLength(x))

let maker (i: Int) =
    (let xs = build(i % 3 + 1)([])
    in
        given (k: Int) -> lengths(xs)(k))

let app f = f(0)

let store f = (f(0), 1)

let named (own: Int -> Int) =
    given (_z: Int) -> own

let recursive walk (i: Int) (f: Int -> Int -> Int) (acc: Int) =
    if i == 0
    then acc
    else walk(i - 1)(f)(acc + f(0)(i))

let run (k: Int) =
    (let own = maker(k)
    in
        let f = named(own)
        in
            let direct = f(1)
            in
                let asked = app(f)
                in
                    match store(given (_z: Int) -> own) with
                        | (g, n) -> direct(1) + asked(2) + g(n) + walk(3)(f)(0) + own(4))

let recursive rounds (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else rounds(i - 1)(acc + run(i))

let recursive keep (i: Int) acc =
    if i <= 0
    then acc
    else
        keep(i - 1)(store(i
        |> maker
        |> named) :: acc)

let recursive total ps (acc: Int) =
    match ps with
        | [] -> acc
        | (g, n) :: rest -> total(rest)(acc + g(n))

let own = maker(2)

let topLevel (u: Int) = own

let kept = keep(100000)([])

let keptOwn =
    store(given (_z: Int) -> own)

let again = app(topLevel)

let noise =
    []
    |> build(1000)
    |> Ashes.Collection.List.length

let show u =
    Ashes.Text.fromInt(total(kept)(0)) + " " + Ashes.Text.fromInt(total(keep(0)([]))(0)) + " " + Ashes.Text.fromInt(total(keep(1)([]))(0)) + " " + Ashes.Text.fromInt(total(keep(2)([]))(0)) + " " + Ashes.Text.fromInt(rounds(200)(0)) + " " + Ashes.Text.fromInt(total([keptOwn])(0) + again(1) + own(2))

Ashes.IO.print(usedThunk(0) + " " + show(Unit) + " | " + show(Unit) + " " + Ashes.Text.fromInt(noise))
