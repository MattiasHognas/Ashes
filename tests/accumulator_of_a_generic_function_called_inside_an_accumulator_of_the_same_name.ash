// expect: 110,70,32,33,110,50,67,34,315,|33,31,50,|yy/yyy/yy/yyy/yy/yyy/|yynnnnss
type Rec(a) =
    | item: a
    | count: Int
    deriving {Eq}

trait Say(a) =
    | say : a -> Str

implement Say(Str) =
    | say =
        given (s) -> s + "."

implement Say(Int) =
    | say =
        given (n) -> Ashes.Text.fromInt(n) + ","

let str (n: Int) = "s" + Ashes.Text.fromInt(n)

let recursive texts i acc =
    if i == 0
    then acc
    else texts(i - 1)([str(i % 3)] :: acc)

let recursive same w xs acc =
    match xs with
        | [] -> acc
        | v :: rest ->
            same(w)(rest)(if v == w
            then acc + "y"
            else acc)

let recursive other w xs acc =
    match xs with
        | [] -> acc
        | v :: rest ->
            other(w)(rest)(if v != w
            then acc + "n"
            else acc)

let recursive less w xs acc =
    match xs with
        | [] -> acc
        | v :: rest ->
            less(w)(rest)(if v < w
            then acc + "l"
            else acc)

let recursive some w xs acc =
    match xs with
        | [] -> acc
        | v :: rest ->
            some(w)(rest)(if Some(v) == w
            then acc + "s"
            else acc)

let recursive okay w xs acc =
    match xs with
        | [] -> acc
        | Ok(v) :: rest ->
            okay(w)(rest)(if Some(v) == w
            then acc + "o"
            else acc)
        | Error(_) :: rest -> okay(w)(rest)(acc)

let recursive tupled w xs acc =
    match xs with
        | [] -> acc
        | v :: rest ->
            tupled(w)(rest)(if (v, 1) == w
            then acc + "t"
            else acc)

let recursive kept w xs acc =
    match xs with
        | [] -> acc
        | v :: rest ->
            kept(w)(rest)(if Rec(item = v, count = 1) == w
            then acc + "r"
            else acc)

let recursive spoken xs acc =
    match xs with
        | [] -> acc
        | v :: rest ->
            spoken(rest)(if Ashes.Text.byteLength(Say.say(v)) > 2
            then acc + Say.say(v)
            else acc)

let all i w =
    same(w)(texts(i + 4)([]))("") + other(w)(texts(i + 4)([]))("") + some(Some(w))(texts(i + 4)([]))("")

let recursive total i acc =
    if i == 0
    then acc
    else
        total(i - 1)(acc + Ashes.Text.byteLength(same([str(1)])(texts(i + 5)([]))("")))

let recursive totalLiteral i acc =
    if i == 0
    then acc
    else
        totalLiteral(i - 1)(acc + Ashes.Text.byteLength(same("s1")(["s1", str(i % 2), "s1", str(1)])("")))

let recursive totalOther i acc =
    if i == 0
    then acc
    else
        totalOther(i - 1)(acc + Ashes.Text.byteLength(other(str(i))([str(1), "s2", str(3), "s4"])("")))

let recursive totalLess i acc =
    if i == 0
    then acc
    else
        totalLess(i - 1)(acc + Ashes.Text.byteLength(less(i)([1, 2, i - 1, 0])("")))

let recursive totalSome w i acc =
    if i == 0
    then acc
    else
        totalSome(w)(i - 1)(acc + Ashes.Text.byteLength(some(w)(texts(i + 5)([]))("")))

let recursive totalOkay i acc =
    if i == 0
    then acc
    else
        totalOkay(i - 1)(acc + Ashes.Text.byteLength(okay(Some([str(1)]))([Ok([str(i % 2)]), Error(i), Ok(["s1"]), Ok([str(1)])])("")))

let recursive totalTupled i acc =
    if i == 0
    then acc
    else
        totalTupled(i - 1)(acc + Ashes.Text.byteLength(tupled((str(1), 1))(["s1", str(i % 3), "s1", "s1"])("")))

let recursive totalKept i acc =
    if i == 0
    then acc
    else
        totalKept(i - 1)(acc + Ashes.Text.byteLength(kept(Rec(item = str(1), count = i % 2))(["s1", str(i % 3), "s1", "s1"])("")))

let recursive totalSpoken i acc =
    if i == 0
    then acc
    else
        totalSpoken(i - 1)(acc + Ashes.Text.byteLength(spoken([i, 100, i * 10])("")) + Ashes.Text.byteLength(spoken([str(i), "a", "bc"])("")))

// The outer accumulator is a text too, and grows by what the inner one answers.
let recursive line i acc =
    if i == 0
    then acc
    else line(i - 1)(acc + same("s1")(["s1", str(i % 2), "s1"])("") + "/")

// The inner accumulator belongs to a recursion written inside the outer one's argument.
let recursive totalLocal i acc =
    if i == 0
    then acc
    else
        totalLocal(i - 1)(acc + Ashes.Text.byteLength(let recursive walk n acc =
            if n == 0
            then acc
            else
                walk(n - 1)(if n % 3 == 0
                then acc + "w"
                else acc)
        in walk(i + 7)("")))

// A helper small enough to be spliced into the argument.
let grown acc c =
    if c
    then acc + "g"
    else acc

let recursive totalHelper i acc =
    if i == 0
    then acc
    else
        totalHelper(i - 1)(acc + Ashes.Text.byteLength(grown(grown(str(i))(i % 2 == 0))(true)))

// A generic function without a constraint, copied for the type of its list.
let recursive marked f xs acc =
    match xs with
        | [] -> acc
        | v :: rest ->
            marked(f)(rest)(if f(v)
            then acc + "m"
            else acc)

let recursive totalMarked i acc =
    if i == 0
    then acc
    else
        totalMarked(i - 1)(acc + Ashes.Text.byteLength(marked(given (n) -> n % 2 == 1)([1, 1, i, 3])("")) + Ashes.Text.byteLength(marked(given (s) -> Ashes.Text.byteLength(s) > 1)([str(i), "a", str(1)])("")))

let recursive numbers xs acc =
    match xs with
        | [] -> acc
        | n :: rest -> numbers(rest)(acc + Ashes.Text.fromInt(n) + ",")

Ashes.IO.print(numbers([total(20)(0), totalLiteral(20)(0), totalOther(9)(0), totalLess(9)(0), totalSome(Some([str(1)]))(20)(0), totalOkay(20)(0), totalTupled(20)(0), totalKept(20)(0), totalSpoken(20)(0)])("") + numbers([totalLocal(9)(0), totalHelper(9)(0), totalMarked(9)(0)])("|") + "|" + line(6)("") + "|" + all(2)([str(1)]))
