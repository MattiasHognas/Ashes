// expect: t0/t1,t1,t2/t3,t3,t4/t5,t5,t6/t7,t7,t8/t9,t9,t10/t11,t16/t17,t1,t12/t13,t13,t11,t14/t15,t15,#t1,t2/t3,t3,t4/t5,t5,t6/t7,t7,t8/t9,t9,t10/t11,t11,t17,t2/t3,t13,t14/t15,t12/t13,t15,t16/t17,#t2/t3,t3,t4/t5,t5,t6/t7,t7,t8/t9,t9,t10/t11,t11,t12/t13,t18/t19,t3,t14/t15,t15,t13,t16/t17,t17,#t7,t8/t9,t9,t10/t11,t11,t12/t13,t13,t14/t15,t15,t16/t17,t17,t23,t8/t9,t19,t20/t21,t18/t19,t21,t22/t23,|t3,t2/t3,t1,##t3,t2/t3,t1,|1t1:t2#2t2:t3#3t3:t4|t1#t2#t3|300
// A function without a loop builds a tuple, a record, a list or a constructor cell over its
// parameter and answers the parameter, or a value over it, read back out of that cell. The caller
// hands over a value nothing else holds, so the answer is its only reader. The function is called
// directly, through a name, as a function value, with its arguments in either order, for more than
// one type, and behind a helper that builds the cell or takes it apart. Every answer is kept in a
// list and read after further allocations.
type Hold =
    | Fn(Str, Unit -> Str)
    | Plain(Str)

type Pack =
    | hold: Hold
    | num: Int

type Two(a, b) =
    | Two(a, b)

let cl s =
    given (u: Unit) -> s

let tx i = "t" + Ashes.Text.fromInt(i)

let mk i =
    if i % 2 == 0
    then
        i + 1
        |> tx
        |> cl
        |> Fn(tx(i))
    else
        i
        |> tx
        |> Plain

let mk3 i = (i, tx(i), [tx(i + 1)])

let recursive holds i =
    if i == 0
    then []
    else mk(i) :: holds(i - 1)

let show v =
    match v with
        | Fn(s, f) -> s + "/" + f(Unit)
        | Plain(s) -> s

let recursive shows vs =
    match vs with
        | [] -> ""
        | v :: r -> show(v) + "," + shows(r)

let show3 v =
    match v with
        | (k, s, js) -> Ashes.Text.fromInt(k) + s + ":" + Ashes.Text.join(",")(js)

let direct st =
    (let w = (st, 1)
    in
        match w with
            | (a, _) -> a)

let second st i =
    (let w = (i, st)
    in
        match w with
            | (_, a) -> a)

let curried i st =
    match (st, i) with
        | (a, _) -> a

let deep i st =
    (let w = (((((st, 1), 2), 3), 4), i)
    in
        match w with
            | (((((a, _), _), _), _), _) -> a)

let wrapped i st =
    (let w = (Some(st), i)
    in
        match w with
            | (a, _) -> a)

let named i st =
    (let w = Pack(hold = st, num = i)
    in w.hold)

let taken i st =
    (let w = Pack(hold = st, num = i)
    in
        match w with
            | Pack(h, _) -> h)

let updated (p: Pack) st =
    (let w = p with hold = st
    in w.hold)

let two i st =
    (let w = Two(st)(i)
    in
        match w with
            | Two(a, _) -> a)

let listed i st =
    (let w = [st, mk(i + 1)]
    in
        match w with
            | a :: _ -> a
            | [] -> mk(0))

let later i st =
    (let w = [mk(i + 1), st]
    in
        match w with
            | _ :: b :: _ -> b
            | _ -> mk(0))

let pack a b = (a, b)

let packed i st =
    match pack(st)(i) with
        | (a, _) -> a

let first p =
    match p with
        | (a, _) -> a

let unpacked i st = first((st, i))

let tailOf xs i =
    match (xs, i) with
        | (_ :: t, _) -> t
        | _ -> []

let headOf xs i =
    match (xs, i) with
        | (h :: _, _) -> h
        | _ -> mk(0)

let recursive counted i st =
    if i <= 0
    then (st, i)
    else
        match counted(i - 1)(st) with
            | (a, b) -> (a, b + 1)

let apply f x = f(x)

let answered f st =
    match f(st) with
        | (a, _) -> a

// Each caller answers the call's result as its own, right behind the argument's release.
let ofDirect n =
    n
    |> mk
    |> direct

let ofSecond n =
    second(mk(n + 1))(n)

let ofCurried n =
    n + 2
    |> mk
    |> curried(n)

let ofDeep n =
    n + 3
    |> mk
    |> deep(n)

let ofNamed n =
    n + 4
    |> mk
    |> named(n)

let ofUpdated n =
    n + 5
    |> mk
    |> updated(Pack(hold = Plain("z"), num = n))

let ofTwo n =
    n + 6
    |> mk
    |> two(n)

let ofListed n =
    n + 7
    |> mk
    |> listed(n)

let ofLater n =
    n + 8
    |> mk
    |> later(n)

let ofPacked n =
    n + 9
    |> mk
    |> packed(n)

let ofUnpacked n =
    n + 10
    |> mk
    |> unpacked(n)

let ofTaken n =
    n + 16
    |> mk
    |> taken(n)

let ofHead n =
    headOf(holds(n + 1))(n)

let ofApplied n =
    n + 12
    |> mk
    |> apply(curried(n))

let ofAnswered n =
    n + 11
    |> mk
    |> answered(given (x) -> (x, n))

let ofPartial n =
    (let g = two(n)
    in
        let v = mk(n + 13)
        in g(v))

let ofWrapped n =
    n + 14
    |> mk
    |> wrapped(n)

let ofCounted n =
    n + 15
    |> mk
    |> counted(n)

let many n =
    [
        ofDirect(n),
        ofSecond(n),
        ofCurried(n),
        ofDeep(n),
        ofNamed(n),
        ofUpdated(n),
        ofTwo(n),
        ofListed(n),
        ofLater(n),
        ofPacked(n),
        ofUnpacked(n),
        ofTaken(n),
        ofHead(n),
        ofApplied(n),
        ofPartial(n),
        ofAnswered(n),
        match ofWrapped(n) with
            | Some(q) -> q
            | None -> mk(0),
        match ofCounted(n) with
            | (a, _) -> a
    ]

let kept = [many(0), many(1), many(2), many(7)]

let tails =
    [tailOf(holds(4))(1), tailOf(holds(1))(2), second(holds(3))(3)]

let triples =
    [second(mk3(1))(1), 2
    |> mk3
    |> curried(2), 3
    |> mk3
    |> direct]

let texts =
    [second(tx(1))(1), 2
    |> tx
    |> curried(2), 3
    |> tx
    |> direct]

let recursive burn n acc =
    if n == 0
    then acc
    else burn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let noise =
    []
    |> burn(300)
    |> Ashes.Collection.List.length

Ashes.IO.print(Ashes.Text.join("#")(Ashes.Collection.List.map(shows)(kept)) + "|" + Ashes.Text.join("#")(Ashes.Collection.List.map(shows)(tails)) + "|" + Ashes.Text.join("#")(Ashes.Collection.List.map(show3)(triples)) + "|" + Ashes.Text.join("#")(texts) + "|" + Ashes.Text.fromInt(noise))
