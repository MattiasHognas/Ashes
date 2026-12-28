// expect: 1s1299;1d2299;1l3299;1d4299;1s2299;1d5299o;6d6299;1d7299;1d1299;0;13;732;100;5000
// Functions return a closure over a record with a list of a hundred texts: built in the call, bound
// by a let, picked by an if, captured by another closure, stored in a pair and a record, the last of
// a loop's, and one over a list the caller keeps. Each is called after 5,000 further allocations, and
// 0, 1 and 50 are called and dropped in a loop. A thunk kept in a list keeps the closures in the arena.
let thunk f x =
    given (_u) -> f(x)

let storedThunks =
    [thunk(given (s: Str) -> s + "!")("used"), thunk(given (s: Str) -> s + "?")("kept")]

type Item =
    | name: Str
    | tags: List(Str)

let num (n: Int) = Ashes.Text.fromInt(n)

let recursive many k n =
    if k == 0
    then []
    else "a" + num(n) :: many(k - 1)(n)

let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)("filler" + num(n) :: acc)

let read (item: Item) =
    given (k: Int) ->
        num(k) + item.name + num(item.tags
        |> Ashes.Text.join(",")
        |> Ashes.Text.byteLength)

let sharedTags = many(100)(1)

let shared n = read(Item(name = "s" + num(n), tags = sharedTags))

let direct n = read(Item(name = "d" + num(n), tags = many(100)(n)))

let viaLet n =
    (let tags = many(100)(n)
    in
        let f = read(Item(name = "l" + num(n), tags = tags))
        in f)

let viaIf n =
    (let f = direct(n)
    in
        if n > 3
        then f
        else shared(n))

let over n =
    (let f = direct(n)
    in
        given (k: Int) -> f(k) + "o")

type Held =
    | call: Int -> Str
    | at: Int

let pair n = (direct(n), n)

let held n = Held(call = direct(n), at = n)

let recursive last n f =
    if n == 0
    then f
    else
        n
        |> direct
        |> last(n - 1)

let recursive sum n acc =
    if n == 0
    then acc
    else
        sum(n - 1)(acc + Ashes.Text.byteLength(direct(n)(1)) + Ashes.Text.byteLength(over(n)(1)))

let a = shared(1)

let b = direct(2)

let c = viaLet(3)

let d = viaIf(4)

let e = viaIf(2)

let f = over(5)

let g = pair(6)

let h = held(7)

let i =
    9
    |> shared
    |> last(5)

let sums =
    num(sum(0)(0)) + ";" + num(sum(1)(0)) + ";" + num(sum(50)(0))

let noise = churn(5000)([])

let gv =
    match g with
        | (x, n) -> x(n)

Ashes.IO.print(a(1) + ";" + b(1) + ";" + c(1) + ";" + d(1) + ";" + e(1) + ";" + f(1) + ";" + gv + ";" + h.call(1) + ";" + i(1) + ";" + sums + ";" + num(Ashes.Collection.List.length(sharedTags)) + ";" + num(noise))
