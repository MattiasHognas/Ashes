// expect: used! 2006ab7!ab7! 4p3!p3! 4 0 5 10 500000
// A constructor holding a string its function owns beside a tuple a call or a constrained value
// handed back (`Held(tag)(same(p))`): the field took a reference of its own to the string, and the
// constructor, an arena cell for the closure it holds too, released nothing. The function returns a
// copy sharing nothing with either and releases the reference. Kept values are read after 1,000
// further allocations; the string is empty on one path; 0, 1, 2 and 100,000 rounds. Beside a used declining thunk.
type Held(a) =
    | Held(Str, a)
    | Empty

let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let tagOf (xs: List(Str)) =
    match xs with
        | h :: _ -> h + "!"
        | [] -> "none"

let same q = q

let wrapped (xs: List(Str)) =
    (let tag = tagOf(xs)
    in
        let pairUp x = (x + x, tag)
        in
            let p = (pairUp, 1)
            in
                p
                |> same
                |> Held(tag))

let ofHeld (n: Int) h =
    match h with
        | Held(s, (f, k)) ->
            match f(n) with
                | (a, t) -> Ashes.Text.fromInt(a * k) + s + t
        | Empty -> ""

let recursive noise (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else noise(n - 1)(Ashes.Text.fromInt(n) + "zzzzzzzzzzzzzzzz" :: acc)

let direct (c: Bool) (xs: List(Str)) =
    if c
    then
        let tag = tagOf(xs)
        in
            let pairUp x = (x + x, tag)
            in
                let p = (pairUp, 1)
                in Held(tag)(p)
    else Empty

let kept = wrapped(["ab" + Ashes.Text.fromInt(7)])

let keptDirect = direct(true)(["p" + Ashes.Text.fromInt(3)])

let recursive loop (n: Int) (acc: Int) =
    if n == 0
    then acc
    else
        let k = [Ashes.Text.fromInt(n % 10)]
        in
            loop(n - 1)(acc + Ashes.Text.byteLength(ofHeld(1)(wrapped(k)) + ofHeld(2)(direct(n > 100000)(k))))

let s = noise(1000)([])

Ashes.IO.print(usedThunk(0) + " " + ofHeld(s + 3)(kept) + " " + ofHeld(2)(keptDirect) + " " + Ashes.Text.fromInt(Ashes.Text.byteLength(ofHeld(1)(direct(false)([])) + "four")) + " " + Ashes.Text.fromInt(loop(0)(0)) + " " + Ashes.Text.fromInt(loop(1)(0)) + " " + Ashes.Text.fromInt(loop(2)(0)) + " " + Ashes.Text.fromInt(loop(100000)(0)))
