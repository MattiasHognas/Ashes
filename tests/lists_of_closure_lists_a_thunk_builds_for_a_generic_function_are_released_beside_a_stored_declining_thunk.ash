// expect: 67,84,91,7061560,25used!
// A generic function applies thunks it knows nothing about, and each answers a list whose elements
// hold lists of closures: a literal, cells consed in place, a choice between lists, one list named
// twice, a list in Some, pairs of a string and a list. The caller releases what the thunks built.
// A thousand calls of each, and a kept result read after them.
let thunk f x =
    given (_u) -> f(x)

// The thunk's closures are kept in a list that is read later: its label is held by data, so it
// declines every function type it may be.
let storedThunks =
    [thunk(given (s: Str) -> s + "!")("used"), thunk(given (s: Str) -> s + "?")("kept")]

let usedThunk =
    match storedThunks with
        | t :: _ -> t
        | [] ->
            thunk(given (s: Str) -> s + "?")("none")

let adder (n: Int) =
    given (y: Int) -> y + n

let num (n: Int) = Ashes.Text.fromInt(n)

let recursive applyAll gs =
    match gs with
        | [] -> 0
        | g :: rest -> g(1) + applyAll(rest)

let recursive applyLists ls =
    match ls with
        | [] -> 0
        | l :: rest -> applyAll(l) + applyLists(rest)

let recursive mapS f xs =
    match xs with
        | [] -> []
        | h :: rest -> f(h) :: mapS(f)(rest)

let pairS t u = (t(Unit), u(Unit))

let four =
    given (_u) -> 4

let literal (i: Int) =
    match pairS(four)(given (_u) -> [mapS(adder)([1, 2]), mapS(adder)([i])]) with
        | (a, ls) -> a + applyLists(ls)

let consed (i: Int) =
    match pairS(four)(given (_u) -> mapS(adder)([i]) :: mapS(adder)([i, 2]) :: []) with
        | (a, l :: _) -> a + applyAll(l)
        | (a, []) -> a

let chosen (i: Int) =
    match pairS(four)(given (_u) ->
        if i % 3 == 0
        then []
        else
            if i % 3 == 1
            then [mapS(adder)([i])]
            else [[], mapS(adder)([i, i])]) with
        | (a, ls) -> a + applyLists(ls)

let shared (i: Int) =
    (let l = mapS(adder)([i, i + 1])
    in
        match pairS(four)(given (_u) -> [l, l, mapS(adder)([i])]) with
            | (a, ls) -> a + applyLists(ls) + applyAll(l))

let wrapped (i: Int) =
    match pairS(four)(given (_u) -> Some([mapS(adder)([i]), mapS(adder)([3])])) with
        | (a, Some(ls)) -> a + applyLists(ls)
        | (a, None) -> a

let paired (i: Int) =
    match pairS(four)(given (_u) -> [(num(i), mapS(adder)([i]))]) with
        | (a, (s, l) :: _) -> a + Ashes.Text.length(s) + applyAll(l)
        | (a, []) -> a

let both (i: Int) =
    match pairS(given (_u) -> [mapS(adder)([i])])(given (_u) -> [mapS(adder)([i, 1])]) with
        | (xs, ys) -> applyLists(xs) + applyLists(ys)

let one (i: Int) = literal(i) + consed(i) + chosen(i) + shared(i) + wrapped(i) + paired(i) + both(i)

let recursive repeat (n: Int) (acc: Int) =
    if n == 0
    then acc
    else repeat(n - 1)(acc + one(n))

let kept =
    pairS(four)(given (_u) -> [mapS(adder)([5]), mapS(adder)([6, 7])])

let sums =
    num(one(1)) + "," + num(one(2)) + "," + num(one(3)) + "," + num(repeat(1000)(0))

let late =
    match kept with
        | (a, ls) -> num(a + applyLists(ls))

Ashes.IO.print(sums + "," + late + usedThunk(0))
