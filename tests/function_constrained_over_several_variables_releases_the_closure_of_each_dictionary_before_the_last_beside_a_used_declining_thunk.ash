// expect: used! 2xxk1%+ 2xxw1%+ yy2m2% yy2s1% 2wwl1% 2vvg3% 2vvt1% c1%cc2 7 0 187950
// A function constrained over two or three type variables takes its dictionaries one at a time, and
// each application but the last built a counted closure over the captured string nothing released.
// The function returned whole, stored in a constructor, in a list and in a tuple a call hands back,
// called in its own scope, and called for a scalar: every such closure is released once the last
// application's closure is handed over, and the string the constrained tuple captured with it. Kept
// results read after 1,000 further allocations, in 0 and 2,000 rounds. Beside a used declining thunk.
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
        | h :: _ -> h + "%"
        | [] -> "none"

let same q = q

let makeWhole (xs: List(Str)) =
    (let tag = tagOf(xs)
    in
        let three x y z = (x + x, y + y, z + z, tag)
        in three)

let makeSome (xs: List(Str)) =
    (let tag = tagOf(xs)
    in
        let two x y = (x + x, y + y, tag)
        in Some(two))

let makeList (xs: List(Str)) =
    (let tag = tagOf(xs)
    in
        let two x y = (x + x, y + y, tag)
        in [two, two])

let makeTagged (xs: List(Str)) =
    (let tag = tagOf(xs)
    in
        let two x y = (x + x, y + y, tag)
        in
            let p = (two, 1)
            in same(p))

let callHere (xs: List(Str)) (n: Int) =
    (let tag = tagOf(xs)
    in
        let two x y = (x + x, y + y, tag)
        in
            match two(n)("c") with
                | (a, b, t) -> t + b + Ashes.Text.fromInt(a))

let scalarHere (xs: List(Str)) (n: Int) =
    (let tag = tagOf(xs)
    in
        let size x y =
            Ashes.Text.byteLength(tag) + (if x + x == x
            then 1
            else 0) + (if y + y == y
            then 1
            else 0)
        in size(n)("s") + size("")(n))

let kept = makeWhole(["k" + Ashes.Text.fromInt(1)])

let keptSome = makeSome(["m" + Ashes.Text.fromInt(2)])

let keptTagged = makeTagged(["g" + Ashes.Text.fromInt(3)])

let ofWhole f (n: Int) =
    match f(n)("x")(1.5) with
        | (a, b, c, t) ->
            Ashes.Text.fromInt(a) + b + t + (if c > 2.5
            then "+"
            else "-")

let ofSome m (n: Int) =
    match m with
        | Some(f) ->
            match f("y")(n) with
                | (a, b, t) -> a + Ashes.Text.fromInt(b) + t
        | None -> ""

let ofList (n: Int) =
    match makeList(["l" + Ashes.Text.fromInt(n)]) with
        | f :: _ :: _ ->
            match f(n)("w") with
                | (a, b, t) -> Ashes.Text.fromInt(a) + b + t
        | _ -> ""

let ofTagged p (n: Int) =
    match p with
        | (f, _) ->
            match f(n)("v") with
                | (a, b, t) -> Ashes.Text.fromInt(a) + b + t

let line (n: Int) =
    ofWhole(kept)(n) + " " + ofWhole(makeWhole(["w" + Ashes.Text.fromInt(n)]))(n) + " " + ofSome(keptSome)(n) + " " + ofSome(makeSome(["s" + Ashes.Text.fromInt(n)]))(n) + " " + ofList(n) + " " + ofTagged(keptTagged)(n) + " " + ofTagged(makeTagged(["t" + Ashes.Text.fromInt(n)]))(n) + " " + callHere(["c" + Ashes.Text.fromInt(n)])(n) + " " + Ashes.Text.fromInt(scalarHere(["d" + Ashes.Text.fromInt(n)])(n))

let recursive loop (n: Int) (acc: Int) =
    if n == 0
    then acc
    else
        loop(n - 1)(acc + Ashes.Text.byteLength(line(n)))

let s = noise(1000)([])

Ashes.IO.print(usedThunk(0) + " " + line(s - 999) + " " + Ashes.Text.fromInt(loop(0)(0)) + " " + Ashes.Text.fromInt(loop(2000)(0)))
