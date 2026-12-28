// expect: used! 2006ab7! 9 w3!w3! 17 20 3 192 0 42 98 5799988
// A function returning a closure over a constrained function, or over another closure, that reads a
// string the function owns (`let g = given (y) -> match p with | (f, n) -> f(y + n) in g`), an
// aggregate of such closures, or one beside the string itself: the string's owner was kept for the
// closure and never released. The function returns a copy sharing nothing with what it built and
// releases the owner. Kept closures are called after 1,000 further allocations; a chain of
// closures longer than the copy goes stays as it was built. 0, 1, 2 and 100,000 rounds. Beside a used declining thunk.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let recursive noise (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else noise(n - 1)(Ashes.Text.fromInt(n) + "zzzzzzzzzzzzzzzz" :: acc)

let tagOf (xs: List(Str)) =
    match xs with
        | h :: _ -> h + "!"
        | [] -> "none"

let same q = q

let through (xs: List(Str)) =
    (let tag = tagOf(xs)
    in
        let pairUp x = (x + x, tag)
        in
            let p = (pairUp, 1)
            in
                given (y) ->
                    match p with
                        | (f, n) -> f(y + n))

let holding (xs: List(Str)) =
    (let tag = tagOf(xs)
    in
        let pairUp x = (x + x, tag)
        in
            let hold =
                given (u: Int) -> pairUp(u)
            in hold)

let twice (xs: List(Str)) =
    (let tag = tagOf(xs)
    in
        let pairUp x = (x + x, tag)
        in
            let p = pairUp
            in (p, p))

let tagged (xs: List(Str)) =
    (let tag = tagOf(xs)
    in
        let pairUp x = (x + x, tag)
        in
            let p = (pairUp, tag)
            in same(p))

let nested (c: Bool) (xs: List(Str)) =
    if c
    then
        let tag = tagOf(xs)
        in
            let size (u: Int) = u + Ashes.Text.byteLength(tag)
            in
                let more (u: Int) = size(u) + size(1)
                in
                    let pick x =
                        if x == x
                        then more(2)
                        else 0
                    in
                        given (v: Int) -> pick(v) + more(v)
    else
        given (v: Int) -> v

let recursive chain (n: Int) =
    if n == 0
    then
        given (x: Int) -> x
    else
        let tag = Ashes.Text.fromInt(n) + "k"
        in
            let prev = chain(n - 1)
            in
                given (x: Int) -> prev(x) + Ashes.Text.byteLength(tag) - 1

let lengthOf r =
    match r with
        | (v, t) -> v + Ashes.Text.byteLength(t)

let one (n: Int) =
    (let k = [Ashes.Text.fromInt(n % 10)]
    in
        match (twice(k), tagged(k)) with
            | ((f, g), (h, s)) ->
                lengthOf(holding(k)(n % 7)) + lengthOf(f(1)) + lengthOf(g(1)) + lengthOf(h(2)) + Ashes.Text.byteLength(s) + nested(true)(k)(3) + nested(n > 1)(k)(3) + chain(3)(1))

let recursive loop (n: Int) (acc: Int) =
    if n == 0
    then acc
    else loop(n - 1)(acc + one(n))

let kept = through(["ab" + Ashes.Text.fromInt(7), "cd"])

let keptHold = holding(["h" + Ashes.Text.fromInt(3)])

let keptTagged = tagged(["w" + Ashes.Text.fromInt(3)])

let keptNested = nested(true)(["n" + Ashes.Text.fromInt(3)])

let keptChain = chain(100)

let s = noise(1000)([])

match (kept(s + 2), keptTagged) with
    | ((v, t), (f, u)) ->
        match f(1) with
            | (_, w) ->
                Ashes.IO.print(usedThunk(0) + " " + Ashes.Text.fromInt(v) + t + " " + Ashes.Text.fromInt(3
                |> keptHold
                |> lengthOf) + " " + w + u + " " + Ashes.Text.fromInt(keptNested(1)) + " " + Ashes.Text.fromInt(keptNested(4)) + " " + Ashes.Text.fromInt(chain(3)(0)) + " " + Ashes.Text.fromInt(keptChain(0)) + " " + Ashes.Text.fromInt(loop(0)(0)) + " " + Ashes.Text.fromInt(loop(1)(0)) + " " + Ashes.Text.fromInt(loop(2)(0)) + " " + Ashes.Text.fromInt(loop(100000)(0)))
