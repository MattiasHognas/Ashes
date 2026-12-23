// expect: h2r4,r6h3,h212,1h11,h2h212,s3..e.21,h2r4, h0r0,none,a,h0,h0,h0h0,se,r2h1,j1z,1b1,t1h1,1h11,1,e.s1,h2r4,none12,12a12,h212,12h2,h2h212,e..s21, 23293used!
// The branches of an if store one owned value beside a closure capturing the other, by turns, in a
// pair, a list, a record, a constructor or a tuple of closures, or in one branch only; every part is
// read after 1,000 further allocations and in a loop.
// Beside a used declining thunk.

let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let recursive build (i: Int) acc =
    if i <= 0
    then acc
    else build(i - 1)(Ashes.Text.fromInt(i) :: acc)

let recursive joinAll acc xs =
    match xs with
        | [] -> acc
        | x :: rest -> joinAll(acc + x)(rest)

let noise (k: Int) =
    []
    |> build(k)
    |> joinAll("")
    |> Ashes.Text.length

type Holder =
    | text: Str
    | run: Unit -> Str

type Pack =
    | Pack(List(Str), Unit -> Str)
    | Bare(Str)

let swapped (n: Int) =
    (let h = "h" + Ashes.Text.fromInt(n)
    in
        let r = "r" + Ashes.Text.fromInt(n * 2)
        in
            if n % 2 == 0
            then
                (h, given (u: Unit) -> r)
            else
                (r, given (u: Unit) -> h))

let oneSide (n: Int) =
    (let xs = build(n)([])
    in
        if n % 2 == 0
        then
            ("none", given (u: Unit) -> joinAll("")(xs))
        else
            (joinAll("j")(xs), given (u: Unit) -> "z"))

let sameBoth (n: Int) =
    (let xs = build(n)([])
    in
        if n % 2 == 0
        then
            (xs, given (u: Unit) -> joinAll("a")(xs))
        else
            (xs, given (u: Unit) -> joinAll("b")(xs)))

let held (n: Int) =
    (let h = "h" + Ashes.Text.fromInt(n)
    in
        let xs = build(n)([])
        in
            if n % 2 == 0
            then
                Holder(text = h, run = given (u: Unit) -> joinAll("")(xs))
            else
                Holder(text = joinAll("t")(xs), run = given (u: Unit) -> h))

let packed (n: Int) =
    (let h = "h" + Ashes.Text.fromInt(n)
    in
        let xs = build(n)([])
        in
            if n % 2 == 0
            then
                Pack(xs)(given (u: Unit) -> h)
            else
                Pack(xs)(given (u: Unit) -> h + joinAll("")(xs)))

let listed (n: Int) =
    (let h = "h" + Ashes.Text.fromInt(n)
    in
        let xs = build(n)([])
        in
            if n % 2 == 0
            then
                [given (u: Unit) -> h, given (u: Unit) -> joinAll(h)(xs)]
            else
                [given (u: Unit) -> joinAll("")(xs)])

let recursive carry (i: Int) (st: (Str, Unit -> Str)) =
    if i == 0
    then st
    else
        match st with
            | (a, f) ->
                let h = a + Ashes.Text.fromInt(i)
                in
                    let r = f(Unit) + "."
                    in
                        carry(i - 1)(if i % 2 == 0
                        then
                            (h, given (u: Unit) -> r)
                        else
                            (r, given (u: Unit) -> h))

let use2 (p: (Str, Unit -> Str)) =
    match p with
        | (a, f) -> a + f(Unit) + ","

let useXs (p: (List(Str), Unit -> Str)) =
    match p with
        | (xs, f) -> joinAll("")(xs) + f(Unit) + ","

let useHolder (h: Holder) =
    match h with
        | Holder { text = t, run = f } -> t + f(Unit) + ","

let usePack (p: Pack) =
    match p with
        | Pack(xs, f) -> joinAll("")(xs) + f(Unit) + ","
        | Bare(s) -> s + ","

let recursive useAll (acc: Str) (fs: List(Unit -> Str)) =
    match fs with
        | [] -> acc + ","
        | f :: rest -> useAll(acc + f(Unit))(rest)

let all (n: Int) =
    use2(swapped(n)) + use2(oneSide(n)) + useXs(sameBoth(n)) + useHolder(held(n)) + usePack(packed(n)) + useAll("")(listed(n)) + use2(carry(n)(("s", given (u: Unit) -> "e")))

let recursive loop (i: Int) (acc: Int) =
    if i == 0
    then acc
    else
        loop(i - 1)(acc + Ashes.Text.length(all(i % 5)))

let s2 = swapped(2)

let s3 = swapped(3)

let h2 = held(2)

let p1 = packed(1)

let l2 = listed(2)

let c3 =
    carry(3)(("s", given (u: Unit) -> "e"))

let z = noise(1000)

use2(s2) + use2(s3) + useHolder(h2) + usePack(p1) + useAll("")(l2) + use2(c3) + use2(s2) + " " + all(0) + all(1) + all(2) + " " + Ashes.Text.fromInt(z + loop(500)(0)) + usedThunk(0) |> Ashes.IO.print
