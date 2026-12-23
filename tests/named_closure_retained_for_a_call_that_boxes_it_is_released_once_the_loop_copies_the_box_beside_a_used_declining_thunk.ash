// expect: used! 81 2268 81 68 49 57345 1000 81
// The declining helper is used: called once, its result printed before the rest.
type Box =
    | name: Str
    | run: Int -> Int

type Held =
    | Held(Int -> Int, Str)
    | Empty

let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let num (n: Int) = Ashes.Text.fromInt(n)

let box (f: Int -> Int) =
    Box(name = "b" + num(f(0)), run = f)

let held (f: Int -> Int) (s: Str) =
    if f(0) > 1000
    then Empty
    else Held(f)(s)

let same (f: Int -> Int) = (f, 1)

let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)("item-" + num(n) :: acc)

let adders (k: Int) =
    [given (x) -> x + k, given (x) -> x * k, given (x) -> x]

let recursive boxes xs acc =
    match xs with
        | [] -> acc
        | head :: rest -> boxes(rest)(box(head) :: acc)

let recursive helds xs acc =
    match xs with
        | [] -> acc
        | head :: rest ->
            helds(rest)(held(head)("h" + num(head(1))) :: acc)

let recursive pairs xs acc =
    match xs with
        | [] -> acc
        | head :: rest -> pairs(rest)(same(head) :: acc)

// The same closure boxed twice, and the last box carried by itself.
let recursive last xs (kept: Box) =
    match xs with
        | [] -> kept
        | head :: rest ->
            last(rest)(if head(1) > 3
            then box(head)
            else kept)

let recursive ofBoxes xs (n: Int) =
    match xs with
        | [] -> n
        | b :: rest -> ofBoxes(rest)(n * 3 + b.run(2) + Ashes.Text.length(b.name))

let recursive ofHelds xs (n: Int) =
    match xs with
        | [] -> n
        | Held(f, s) :: rest -> ofHelds(rest)(n * 3 + f(2) + Ashes.Text.length(s))
        | Empty :: rest -> ofHelds(rest)(n)

let recursive ofPairs xs (n: Int) =
    match xs with
        | [] -> n
        | (f, k) :: rest -> ofPairs(rest)(n * 3 + f(2) + k)

let lastRun (i: Int) =
    match (given (x) -> x)
    |> box
    |> last(adders(i)) with
        | b -> b.run(i)

let recursive go (i: Int) (acc: Int) =
    if i == 0
    then acc
    else
        go(i - 1)((acc + ofBoxes(boxes(adders(i))([]))(0) + ofHelds(helds(adders(i))([]))(0) + ofPairs(pairs(adders(i))([]))(0) + lastRun(i)) % 100003)

let fs = adders(5)

let keptBoxes = boxes(fs)([])

let keptAgain =
    []
    |> boxes(fs)
    |> boxes(fs)

let keptHelds = helds(fs)([])

let noise = churn(1000)([])

Ashes.IO.print(usedThunk(Unit) + " " + num(ofBoxes(keptBoxes)(0)) + " " + num(ofBoxes(keptAgain)(0)) + " " + num(ofHelds(keptHelds)(0)) + " " + num(ofPairs(pairs(fs)([]))(0)) + " " + num(lastRun(7)) + " " + num(go(100)(0)) + " " + num(Ashes.Collection.List.length(noise)) + " " + num(ofBoxes(keptBoxes)(0)))
