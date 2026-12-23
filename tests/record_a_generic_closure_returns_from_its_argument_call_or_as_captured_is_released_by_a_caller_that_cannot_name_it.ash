// expect: 0,8,16,800000;0,7,14,700000;0,7,14,700000;0,8,16,800000;used!3-4500,used3-4500,used3-4500
// A top-level closure a generic function returned yields a record: the record its argument's call
// made, the record it captured, or the captured record through an identity argument, and the same
// through a closure ignoring its parameter. A caller that cannot name the closure asks for the
// whole result and releases a record made for it; a captured one is retained and released. Run 0,
// 1, 2 and 100,000 times, and read after 1,000 further allocations.
type R =
    | name: Str
    | n: Int

let inner f x flag =
    given (_u) ->
        if flag
        then f(x)
        else x

let pick f x flag =
    given (u) ->
        if flag
        then f(x)
        else x

let made =
    pick((given (r: R) -> r with name = r.name + "!"))(R(name = "used", n = 3))(true)

let captured =
    pick((given (r: R) -> r with name = r.name + "!"))(R(name = "used", n = 3))(false)

let same =
    pick(given (r: R) -> r)(R(name = "used", n = 3))(true)

let ignoring =
    inner((given (r: R) -> r with name = r.name + "!"))(R(name = "used", n = 3))(true)

let size (r: R) = Ashes.Text.byteLength(r.name) + r.n

let recursive useMade (n: Int) (acc: Int) =
    if n == 0
    then acc
    else
        useMade(n - 1)(acc + size(made(n)))

let recursive useCaptured (n: Int) (acc: Int) =
    if n == 0
    then acc
    else
        useCaptured(n - 1)(acc + size(captured(n)))

let recursive useSame (n: Int) (acc: Int) =
    if n == 0
    then acc
    else
        useSame(n - 1)(acc + size(same(n)))

let recursive useIgnoring (n: Int) (acc: Int) =
    if n == 0
    then acc
    else
        useIgnoring(n - 1)(acc + size(ignoring(n)))

let recursive filler n acc =
    if n == 0
    then acc
    else filler(n - 1)((n, n + 1, n + 2) :: acc)

let recursive total xs =
    match xs with
        | [] -> 0
        | (a, b, c) :: rest -> a + b + c + total(rest)

let later (t: Int -> R) (n: Int) =
    (let v = t(n)
    in
        let w = filler(1000)([])
        in v.name + Ashes.Text.fromInt(v.n) + "-" + Ashes.Text.fromInt(total(w) % 10000))

let row (use: Int -> Int -> Int) =
    Ashes.Text.fromInt(use(0)(0)) + "," + Ashes.Text.fromInt(use(1)(0)) + "," + Ashes.Text.fromInt(use(2)(0)) + "," + Ashes.Text.fromInt(use(100000)(0))

Ashes.IO.print(row(useMade) + ";" + row(useCaptured) + ";" + row(useSame) + ";" + row(useIgnoring) + ";" + later(made)(1) + "," + later(captured)(2) + "," + later(same)(3))
