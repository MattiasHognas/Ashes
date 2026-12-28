// expect: used! 0,3,7,6500 0.0,2.5,2500.0 0,1,1000 | 0,6,12,8501 0,6,12,8501 0,6,12,8501 0,6,12,8002 | y1y2y3 y1 y1 y1:1 1000
// A loop calls a function that stores a name matched out of an option in a cell and hands it to a
// function it cannot name. In `sum`, `floats` and `numbers` nothing of the cell reaches the next
// iteration, and the reference the cell took is released at the back edge. The next iteration
// of the other loops gets the cell, the name read back out of it, the record around it, the cell at
// every second iteration only, or a list of all the names. Each is read in a later iteration, and
// the last ones after a thousand further allocations.
type Ex =
    | Var(Str)
    | Lit(Int)

type Lowered =
    | temp: Int
    | name: Str
    | cell: Ex

// The declining helper is used: called once, its result printed before the rest.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let shownThunk = Ashes.IO.write(usedThunk(0) + " ")

let recursive active (name: Str) (entries: List((Str, Str))) =
    match entries with
        | [] -> None
        | (key, binding) :: rest ->
            if key == name
            then Some(binding)
            else active(name)(rest)

let entriesOf (k: Int) = [("a", "x" + Ashes.Text.fromInt(k)), ("b", "y" + Ashes.Text.fromInt(k))]

let lowerEx (e: Ex) (n: Int) =
    match e with
        | Var(s) -> Lowered(temp = n, name = s, cell = e)
        | Lit(i) -> Lowered(temp = i, name = "lit", cell = e)

let size (s: Str) = Ashes.Text.byteLength(s)

let sizeOf (e: Ex) =
    match e with
        | Var(s) -> size(s)
        | Lit(i) -> i

let asInt lower (k: Int) =
    match k
    |> entriesOf
    |> active("b") with
        | Some(binding) ->
            match lower(Var(binding))(k) with
                | Lowered { temp = temp, name = kept } -> temp + size(kept)
        | None -> 0

let asFloat lower (k: Int) =
    match k
    |> entriesOf
    |> active("b") with
        | Some(binding) ->
            match lower(Var(binding))(k) with
                | Lowered { name = kept } ->
                    if size(kept) == 2
                    then 2.5
                    else 1.5
        | None -> 0.0

let asName lower (k: Int) =
    match k
    |> entriesOf
    |> active("b") with
        | Some(binding) ->
            match lower(Var(binding))(k) with
                | Lowered { name = kept } -> kept
        | None -> "none"

let asCell lower (k: Int) =
    match k
    |> entriesOf
    |> active("b") with
        | Some(binding) ->
            match lower(Var(binding))(k) with
                | Lowered { cell = cell } -> cell
        | None -> Lit(0)

let asRecord lower (k: Int) =
    match k
    |> entriesOf
    |> active("b") with
        | Some(binding) -> lower(Var(binding))(k)
        | None -> Lowered(temp = 0, name = "none", cell = Lit(0))

let recursive sum (n: Int) (acc: Int) =
    if n == 0
    then acc
    else sum(n - 1)(acc + asInt(lowerEx)(n % 10))

let recursive floats (n: Int) (acc: Float) =
    if n == 0
    then acc
    else floats(n - 1)(acc + asFloat(lowerEx)(n % 10))

let recursive numbers (n: Int) (acc: List(Int)) =
    if n == 0
    then acc
    else numbers(n - 1)(asInt(lowerEx)(n % 10) :: acc)

let recursive cells (n: Int) (last: Ex) (acc: Int) =
    if n == 0
    then (last, acc)
    else
        cells(n - 1)(asCell(lowerEx)(n % 10))(acc + sizeOf(last) + asInt(lowerEx)(n % 10))

let recursive namesOf (n: Int) (last: Str) (acc: Int) =
    if n == 0
    then (last, acc)
    else
        namesOf(n - 1)(asName(lowerEx)(n % 10))(acc + size(last) + asInt(lowerEx)(n % 10))

let recursive records (n: Int) (last: Lowered) (acc: Int) =
    if n == 0
    then (last, acc)
    else
        records(n - 1)(asRecord(lowerEx)(n % 10))(acc + sizeOf(last.cell) + asInt(lowerEx)(n % 10))

let recursive halves (n: Int) (last: Ex) (acc: Int) =
    if n == 0
    then acc
    else
        if n % 2 == 0
        then
            halves(n - 1)(asCell(lowerEx)(n % 10))(acc + sizeOf(last) + asInt(lowerEx)(n % 10))
        else halves(n - 1)(Lit(1))(acc + sizeOf(last) + asInt(lowerEx)(n % 10))

let recursive collected (n: Int) (acc: List(Str)) =
    if n == 0
    then acc
    else collected(n - 1)(asName(lowerEx)(n % 10) :: acc)

let text (n: Int) = Ashes.Text.fromInt(n)

let four f =
    text(f(0)) + "," + text(f(1)) + "," + text(f(2)) + "," + text(f(1000))

let second pair =
    match pair with
        | (_, n) -> n

let halfs =
    Ashes.Text.fromFloat(floats(0)(0.0)) + "," + Ashes.Text.fromFloat(floats(1)(0.0)) + "," + Ashes.Text.fromFloat(floats(1000)(0.0))

let count (n: Int) =
    []
    |> numbers(n)
    |> Ashes.Collection.List.length
    |> text

let first = Lowered(temp = 0, name = "first", cell = Lit(3))

let carried =
    four(given (n) ->
        0
        |> cells(n)(Lit(3))
        |> second) + " " + four(given (n) ->
        0
        |> namesOf(n)("abc")
        |> second) + " " + four(given (n) ->
        0
        |> records(n)(first)
        |> second) + " " + four(given (n) -> halves(n)(Lit(3))(0))

let kept = collected(3)([])

let lastCell = cells(3)(Lit(3))(0)

let lastName = namesOf(3)("abc")(0)

let lastRecord = records(3)(first)(0)

let noise =
    []
    |> collected(1000)
    |> Ashes.Collection.List.length

let shownCell =
    match lastCell with
        | (Var(s), _) -> s
        | (Lit(i), _) -> text(i)

let shownName =
    match lastName with
        | (s, _) -> s

let shownRecord =
    match lastRecord with
        | (r, _) -> r.name + ":" + text(r.temp)

Ashes.IO.print(four(given (n) -> sum(n)(0)) + " " + halfs + " " + count(0) + "," + count(1) + "," + count(1000) + " | " + carried + " | " + Ashes.Text.join("")(kept) + " " + shownCell + " " + shownName + " " + shownRecord + " " + text(noise))
