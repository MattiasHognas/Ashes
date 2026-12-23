// expect: used! k5x5 k4x4 k9x9 k2x2 k1x1 | k9x9 k5x5 zk3x3 k2x2 | k6x6 k9x9 k9x9 k3x3 zk2x2 | 2:n5 1:n4 2:n2 | 0,4,8,7786 0,4,8,6086 | k9x9 1000
// A loop conses its own list parameter whole onto its result in one arm, and in the others conses
// this step's list or only calls itself, handing the parameter on, replacing it or consing onto
// the replacement. The arm's cell held the counted result, and a reference to the parameter, and
// released neither. `named` does the same with a record. Runs of zero, one, two and a thousand steps;
// the results and a list the caller still holds are read after a thousand further allocations.
type Named =
    | step: Int
    | name: Str

// The declining helper is used: called once, its result printed before the rest.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let shownThunk = Ashes.IO.write(usedThunk(0) + " ")

let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then acc
    else churn(n - 1)("junk" + Ashes.Text.fromInt(n) :: acc)

let text (n: Int) = Ashes.Text.fromInt(n)

let make (n: Int) = ["k" + text(n), "x" + text(n)]

let recursive handed (n: Int) (known: List(Str)) =
    if n == 0
    then []
    else
        let made = make(n)
        in
            if n % 4 == 3
            then known :: handed(n - 1)(made)
            else made :: handed(n - 1)(known)

let recursive pushed (n: Int) (known: List(Str)) =
    if n == 0
    then []
    else
        let made = make(n)
        in
            if n % 4 == 3
            then pushed(n - 1)("z" :: made)
            else known :: pushed(n - 1)(made)

let recursive mixed (n: Int) (known: List(Str)) =
    if n == 0
    then []
    else
        let made = make(n)
        in
            if n % 3 == 2
            then
                if n == 2
                then mixed(n - 1)("z" :: made)
                else known :: mixed(n - 1)(known)
            else
                if n % 3 == 1
                then known :: mixed(n - 1)(known)
                else made :: mixed(n - 1)(known)

let recursive named (n: Int) (known: Named) =
    if n == 0
    then []
    else
        let made = Named(step = n % 3, name = "n" + text(n))
        in
            if n % 2 == 1
            then known :: named(n - 1)(made)
            else named(n - 1)(made)

let recursive total (xs: List(List(Str))) (acc: Int) =
    match xs with
        | [] -> acc
        | x :: rest ->
            total(rest)(acc + Ashes.Text.byteLength(Ashes.Text.join("")(x)))

let show (xs: List(List(Str))) =
    Ashes.Collection.List.foldLeft(given (s) ->
        given (x) -> s + Ashes.Text.join("")(x) + " ")("")(xs)

let showNamed (xs: List(Named)) =
    Ashes.Collection.List.foldLeft(given (s) ->
        given (x) -> s + text(x.step) + ":" + x.name + " ")("")(xs)

let four f =
    text(f(0)) + "," + text(f(1)) + "," + text(f(2)) + "," + text(f(1000))

let shared = make(9)

let first = handed(5)(shared)

let second = pushed(5)(shared)

let third = mixed(6)(shared)

let fourth = named(5)(Named(step = 2, name = "n5"))

let noise = churn(1000)([])

Ashes.IO.print(show(first) + "| " + show(second) + "| " + show(third) + "| " + showNamed(fourth) + "| " + four(given (n) ->
    total(handed(n)(shared))(0)) + " " + four(given (n) ->
    total(pushed(n)(shared))(0)) + " | " + Ashes.Text.join("")(shared) + " " + text(Ashes.Collection.List.length(noise)))
