// expect: used! 189!,211!,412!, 211!,412!,613!, 21!,41!,42!,62!, 211!,412!, 211!,412!,211!, 211!,412!, 4 42! 576 1000 211!,412!,613!,
// The declining helper is used: called once, its result printed before the rest.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let num (n: Int) = Ashes.Text.fromInt(n)

let tagOf (n: Int) =
    if n == 0
    then "none"
    else num(n) + "!"

// Never called: its closures keep their open types, which no counted value may hold.
let unused y (n: Int) =
    (let tag = tagOf(n)
    in
        let dbl (u: Int) = y + y
        in
            let deep (u: Int) = dbl(u)
            in
                let pairUp (u: Int) = (deep(u), tag)
                in (pairUp, 1))

let two (y: Int) (n: Int) =
    (let tag = tagOf(n)
    in
        let dbl (u: Int) = y + y
        in
            let deep (u: Int) = dbl(u)
            in
                let pairUp (u: Int) = (deep(u), tag)
                in (pairUp, n))

let ofInt p =
    match p with
        | (f, n) ->
            match f(n) with
                | (v, t) -> num(v) + t

let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)("item-" + num(n) :: acc)

let recursive keep (i: Int) acc =
    if i == 0
    then acc
    else keep(i - 1)(two(i)(i + 10) :: acc)

let recursive some (i: Int) acc =
    if i == 0
    then acc
    else
        some(i - 1)(if i % 2 == 0
        then two(i)(i) :: acc
        else acc)

let recursive both (i: Int) acc =
    if i == 0
    then acc
    else both(i - 1)(two(i)(i) :: two(i + 1)(i) :: acc)

let recursive total xs (acc: Str) =
    match xs with
        | [] -> acc
        | x :: rest -> total(rest)(acc + ofInt(x) + ",")

// The kept closures never leave this function.
let inside (n: Int) =
    total(keep(n)([]))("")

let size (n: Int) =
    []
    |> keep(n)
    |> Ashes.Collection.List.length

// The list goes through a function that does not name the loop, and through a second loop.
let through f (n: Int) = f(n)([])

let again (n: Int) =
    []
    |> keep(1)
    |> keep(n)

let firstOf xs =
    match xs with
        | x :: _ -> ofInt(x)
        | [] -> "none"

let recursive go (i: Int) (acc: Int) =
    if i == 0
    then acc
    else
        go(i - 1)(acc + Ashes.Text.byteLength(inside(i % 4) + firstOf(some(5)([]))) + size(i % 3))

let prepended (n: Int) =
    (let r = keep(n)([])
    in two(9)(9) :: r)

let heldPrepended = prepended(2)

let held = keep(3)([])

let heldBoth = both(2)([])

let heldThrough = through(keep)(2)

let heldAgain = again(2)

let noise = churn(1000)([])

let show = total(heldPrepended)("") + " " + total(held)("") + " " + total(heldBoth)("") + " " + total(heldThrough)("") + " " + total(heldAgain)("")

Ashes.IO.print(usedThunk(Unit) + " " + show + " " + inside(2) + " " + num(size(4)) + " " + firstOf(some(5)([])) + " " + num(go(50)(0)) + " " + num(Ashes.Collection.List.length(noise)) + " " + total(held)(""))
