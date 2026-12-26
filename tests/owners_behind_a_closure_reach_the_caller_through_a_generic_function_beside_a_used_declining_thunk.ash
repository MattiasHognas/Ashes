// expect: used! 3425 57
// The declining helper is used: called once, its result printed before the rest.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let recursive churn (n: Int) acc =
    match n with
        | 0 -> acc
        | _ -> churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let recursive join (acc: Str) xs =
    match xs with
        | [] -> acc
        | h :: r -> join(acc + h + ",")(r)

let delayList (xs: List(Str)) =
    given (_u) -> join("")(xs)

let make (n: Int) =
    (let names = churn(n % 3 + 2)([])
    in (n, delayList(names)))

// Hands the owners it received on.
let remake (n: Int) =
    (let p = make(n)
    in
        match p with
            | (m, f) -> (m + 1, f))

let makeList (n: Int) =
    (let names = churn(n % 2 + 1)([])
    in [delayList(names), delayList("x" :: names)])

let recursive keep maker (n: Int) acc =
    if n == 0
    then acc
    else keep(maker)(n - 1)(maker(n) :: acc)

let recursive map f xs =
    match xs with
        | [] -> []
        | x :: rest -> f(x) :: map(f)(rest)

let both f (a: Int) (b: Int) = (f(a), f(b))

let apply f (a: Int) = f(a)

let through f (a: Int) = apply(f)(a)

let readPair p =
    match p with
        | (n, f) ->
            n + Ashes.Text.byteLength(f(0))

let recursive total ps (acc: Int) =
    match ps with
        | [] -> acc
        | p :: rest -> total(rest)(acc + readPair(p))

let recursive readAll fs (acc: Int) =
    match fs with
        | [] -> acc
        | f :: rest ->
            readAll(rest)(acc + Ashes.Text.byteLength(f(0)))

let recursive totalLists ps (acc: Int) =
    match ps with
        | [] -> acc
        | fs :: rest -> totalLists(rest)(acc + readAll(fs)(0))

let readBoth p =
    match p with
        | (a, b) -> readPair(a) + readPair(b)

let round (n: Int) =
    total(keep(make)(3)([]))(0) + total(map(remake)([n, n + 1]))(0) + readBoth(both(make)(n)(n + 1)) + readPair(through(remake)(n)) + totalLists(keep(makeList)(2)([]))(0)

let recursive go (n: Int) (acc: Int) =
    if n == 0
    then acc
    else go(n - 1)(acc + round(n))

let recursive goInline (n: Int) (acc: Int) =
    if n == 0
    then acc
    else
        goInline(n - 1)(acc + total(keep(make)(3)([]))(0) + readPair(apply(make)(n)))

let kept = keep(make)(6)([])

Ashes.IO.print(usedThunk(Unit) + " " + Ashes.Text.fromInt(total(kept)(0) + go(20)(0) + goInline(20)(0)) + " " + Ashes.Text.fromInt(total(kept)(0)))
