// expect: used! 2266685 0 10 22 38 sh3sh3sh3 | 2266685 0 10 22 38 sh3sh3sh3 1000
// A function returns its string parameter inside a constructor beside a closure. The tuple stores a
// deep copy of the constructor, so the string the entry owns is released at the return, also when the
// closure captures the string too. Loops of 0, 1, 2 and 100,000 iterations keep every tuple in a
// list, read twice after 1,000 further allocations.
// Beside a used declining thunk: the thunk is only called, never stored.
type Two =
    | Two(Str, Int)
    | One(Str)

let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)("c" + Ashes.Text.fromInt(n) :: acc)

let some (n: Int) (x: Str) =
    (Some(x), given (k: Int) -> k + n)

let nested (n: Int) (x: Str) =
    (Some(Some(x)), given (k: Int) -> k + n)

let captured (n: Int) (x: Str) =
    (Some(x), given (k: Int) -> k + n + Ashes.Text.byteLength(x))

let armed (n: Int) (x: Str) =
    if n > 1
    then
        (Two(x)(n), given (k: Int) -> k + n)
    else
        (One(x + "?"), given (k: Int) -> k)

let measure p =
    match p with
        | (Some(s), f) -> Ashes.Text.byteLength(s) + f(1)
        | (None, f) -> f(1)

let measureNested p =
    match p with
        | (Some(Some(s)), f) -> Ashes.Text.byteLength(s) + f(1)
        | (_, f) -> f(1)

let measureTwo p =
    match p with
        | (Two(s, n), f) -> Ashes.Text.byteLength(s) + n + f(1)
        | (One(s), f) -> Ashes.Text.byteLength(s) + f(1)

let recursive keep (i: Int) acc =
    if i <= 0
    then acc
    else keep(i - 1)(some(i % 5)("s" + Ashes.Text.fromInt(i)) :: captured(i % 3)("k" + Ashes.Text.fromInt(i)) :: acc)

let recursive total ps (acc: Int) =
    match ps with
        | [] -> acc
        | p :: rest -> total(rest)(acc + measure(p))

let textOf p =
    match p with
        | (Some(s), _) -> s
        | (None, _) -> "none"

let kept = keep(100000)([])

let shared = "sh" + Ashes.Text.fromInt(3)

let one = some(2)(shared)

let two = nested(3)(shared)

let three = armed(4)(shared)

let four = armed(0)(shared)

let five = captured(1)(shared)

let noise =
    []
    |> churn(1000)
    |> Ashes.Collection.List.length

let show u =
    Ashes.Text.fromInt(total(kept)(0)) + " " + Ashes.Text.fromInt(total(keep(0)([]))(0)) + " " + Ashes.Text.fromInt(total(keep(1)([]))(0)) + " " + Ashes.Text.fromInt(total(keep(2)([]))(0)) + " " + Ashes.Text.fromInt(measure(one) + measureNested(two) + measureTwo(three) + measureTwo(four) + measure(five)) + " " + textOf(one) + textOf(five) + shared

Ashes.IO.print(usedThunk(0) + " " + show(Unit) + " | " + show(Unit) + " " + Ashes.Text.fromInt(noise))
