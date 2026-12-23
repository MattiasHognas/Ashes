// expect: used! 3893
// The declining helper is used: called once, its result printed before the rest.
import Ashes.Text
type Item =
    | Item(Str, Int)

let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let recursive digits (i: Int) acc =
    if i <= 0
    then acc
    else digits(i - 1)(Ashes.Text.fromInt(i) :: acc)

let recursive joinAll acc xs =
    match xs with
        | [] -> acc
        | x :: rest -> joinAll(acc + x)(rest)

let mk (n: Int) =
    (let xs = digits(n % 4 + 1)([])
    in
        given (s: Str) -> joinAll("")(xs) + s)

let recursive applied fs (acc: Str) =
    match fs with
        | [] -> acc
        | f :: rest -> applied(rest)(acc + f(","))

let recursive joined (names: List(Str)) (acc: Str) =
    match names with
        | [] -> acc
        | name :: rest -> joined(rest)(acc + name)

let recursive items (values: List(Item)) (acc: Str) =
    match values with
        | [] -> acc
        | Item(name, _) :: rest -> items(rest)(acc + name)

let ofMaybe o =
    match o with
        | Some(fs) -> applied(fs)("")
        | None -> "none"

let recursive build (n: Int) =
    if n <= 0
    then []
    else mk(n) :: build(n - 1)

let recursive names (n: Int) =
    if n <= 0
    then []
    else Ashes.Text.fromInt(n) :: names(n - 1)

let recursive made (n: Int) =
    if n <= 0
    then []
    else
        Item(Ashes.Text.fromInt(n))(n) :: made(n - 1)

let maybe (n: Int) =
    (let f = mk(n)
    in
        if n % 2 == 0
        then Some([f])
        else None)

let maybeTwice (n: Int) =
    (let f = mk(n)
    in Some([f, f]))

let maybeCons (n: Int) =
    (let f = mk(n)
    in Some(f :: []))

let maybeUsed (n: Int) =
    (let f = mk(n)
    in (f("used"), Some([f])))

let onward (n: Int) =
    (let f = mk(n)
    in f :: build(2))

let onwardTwice (n: Int) =
    (let f = mk(n)
    in f :: f :: build(2))

let onwardLet (n: Int) =
    (let f = mk(n)
    in
        let fs = build(2)
        in f :: fs)

let onwardUsed (n: Int) =
    (let f = mk(n)
    in (f("used"), f :: build(1)))

let onwardName (n: Int) =
    (let name = Ashes.Text.fromInt(n) + "!"
    in name :: names(2))

let onwardItem (n: Int) =
    (let item = Item(Ashes.Text.fromInt(n) + "?")(n)
    in item :: made(2))

let recursive keepMaybes (n: Int) acc =
    if n <= 0
    then acc
    else keepMaybes(n - 1)(maybe(n) :: maybeTwice(n) :: maybeCons(n) :: acc)

let recursive keepLists (n: Int) acc =
    if n <= 0
    then acc
    else keepLists(n - 1)(onward(n) :: onwardTwice(n) :: onwardLet(n) :: acc)

let recursive sumMaybes kept (acc: Int) =
    match kept with
        | [] -> acc
        | o :: rest ->
            sumMaybes(rest)(acc + Ashes.Text.byteLength(ofMaybe(o)))

let recursive sumLists kept (acc: Int) =
    match kept with
        | [] -> acc
        | fs :: rest ->
            sumLists(rest)(acc + Ashes.Text.byteLength(applied(fs)("")))

let pairs (n: Int) =
    match (maybeUsed(n), onwardUsed(n)) with
        | ((a, o), (b, fs)) -> Ashes.Text.byteLength(a + ofMaybe(o) + b + applied(fs)(""))

let recursive go (n: Int) (acc: Int) =
    if n <= 0
    then acc
    else
        go(n - 1)(acc + pairs(n) + Ashes.Text.byteLength(joined(onwardName(n))("") + items(onwardItem(n))("")) + Ashes.Text.byteLength(ofMaybe(maybe(n)) + applied(onward(n))("") + applied(onwardTwice(n))("")))

Ashes.IO.print(usedThunk(Unit) + " " + Ashes.Text.fromInt(go(40)(0) + sumMaybes(keepMaybes(30)([]))(0) + sumLists(keepLists(30)([]))(0)))
