// expect: word22word26.,word33word39.;word9,word10;5,7;word22word32.,word23word33.;word42,word43;word52word62.,word53word63.;word72word82,word73word83;word92,word93;word21,word31;word1221word1321.,word1231word1331.;word1024word112.,word1034word113.;word22word26.,word33word39.;word9,word10;word22word26.,word33word39.;word9word22word26.,word10word33word39.;word2word22word26.,word3word33word39.;word22word26.,word33word39.;word22word26.,word33word39.;word22word26.,word33word39.;word9,word10;word22word26.,word33word39.;word22word26.,.;word22word26.,word3.;word9,word3;word21,word31;word32.,word33.;word112.,word113.;word1021,word1031;word26.,word39.;word22,word33;word1221,word1231;word52,word53;word92,word93;word22word26.word22word26.word21,word33word39.word33word39.word31;word22word26.,word88word104.;word22word26.,word88word104.;word2word3.,word3word4.;word21,word31;word3.,word4.;word22word26.,word33word39.;word9,word10;word22,word32;word26.,word39.;word22word26.,word33word39.;word22word26.word9word22word26.,word33word39.word10word33word39.;word22word26.word9word21,word33word39.word10word31;word2word22word26.,word3word33word39.;word22word26.word22word26.,word33word39.word33word39.;word2word3.,word3word4.;word4,word5;word26.,word39.;word22word26.,word33word39.;word21,word31;word22word26.,word33word39.;word22word26.,word33word39.;word22word26.,word44word52.;word21word9,word31word10;word22word26.,word33word39.;word22word26.word22word1,word33word39.word32word1;word22word26.word22,word33word39.word32;word21,word31;word22word26.,word33word39.;word21,word31;word1word22word26.word22word9,word1word33word39.word32word10;word21word22word26.word3,word31word33word39.word3;word21word1word22word26.word2,word31word1word33word39.word2;
// A let binds a record holding a closure and answers one of its fields, whole or in part, in a join, through
// another let, in a new constructor or by a record update: the record goes at the let's end, the field stays.
type In =
    | a: Str
    | b: List(Str)

type Deep =
    | run: Int -> Str
    | dtags: List(Str)

type Cup =
    | Cup(Str)
    | Empty

type Box =
    | Box(Int -> Str, List(Str), Str)

type Rec =
    | go: Int -> Str
    | tags: List(Str)
    | name: Str

type RInts =
    | igo: Int -> Str
    | ints: List(Int)

type RIn =
    | ngo: Int -> Str
    | inner: In

type RCup =
    | cgo: Int -> Str
    | cup: Cup

type RPair =
    | pgo: Int -> Str
    | pair: (Str, List(Str))

type RPairs =
    | qgo: Int -> Str
    | pairs: List((Str, Str))

type ROpt =
    | ogo: Int -> Str
    | opt: Maybe(Str)

type RDeep =
    | dgo: Int -> Str
    | deep: Deep

type RGos =
    | gos: List(Int -> Str)
    | gname: Str

let tx (i: Int) = "word" + Ashes.Text.fromInt(i)

let mk (i: Int) =
    (let t = tx(i)
    in
        given (x: Int) -> t + Ashes.Text.fromInt(x))

let recursive joined xs =
    match xs with
        | [] -> "."
        | x :: rest -> x + joined(rest)

let recursive sum (xs: List(Int)) =
    match xs with
        | [] -> 0
        | x :: rest -> x + sum(rest)

let rec (i: Int) = Rec(go = mk(i), tags = [tx(i * 11), tx(i * 13)], name = tx(i + 7))

let rints (i: Int) = RInts(igo = mk(i), ints = [i, i + 1])

let rin (i: Int) = RIn(ngo = mk(i), inner = In(a = tx(i + 20), b = [tx(i + 30)]))

let rcup (i: Int) =
    RCup(cgo = mk(i), cup = i + 40
    |> tx
    |> Cup)

let rpair (i: Int) = RPair(pgo = mk(i), pair = (tx(i + 50), [tx(i + 60)]))

let rpairs (i: Int) = RPairs(qgo = mk(i), pairs = [(tx(i + 70), tx(i + 80))])

let ropt (i: Int) =
    ROpt(ogo = mk(i), opt = i + 90
    |> tx
    |> Some)

let rdeep (i: Int) = RDeep(dgo = mk(i), deep = Deep(run = mk(i + 100), dtags = [tx(i + 110)]))

let rgos (i: Int) = RGos(gos = [mk(i + 120), mk(i + 130)], gname = tx(i + 3))

let box (i: Int) =
    i + 7
    |> tx
    |> Box(mk(i))([tx(i * 11), tx(i * 13)])

let recursive all (xs: List(Int -> Str)) =
    match xs with
        | [] -> "."
        | x :: rest -> x(1) + all(rest)

let same x = x

let keepTail (xs: List(Str)) =
    match xs with
        | _ :: rest -> rest
        | [] -> []

let k1 (i: Int) =
    (let r = rec(i)
    in r.tags)

let u1 (i: Int) =
    i
    |> k1
    |> joined

let k2 (i: Int) =
    (let r = rec(i)
    in r.name)

let u2 (i: Int) = k2(i)

let k3 (i: Int) =
    (let r = rints(i)
    in r.ints)

let u3 (i: Int) =
    i
    |> k3
    |> sum
    |> Ashes.Text.fromInt

let k4 (i: Int) =
    (let r = rin(i)
    in r.inner)

let u4 (i: Int) =
    (let q = k4(i)
    in q.a + joined(q.b))

let k5 (i: Int) =
    (let r = rcup(i)
    in r.cup)

let u5 (i: Int) =
    match k5(i) with
        | Cup(s) -> s
        | Empty -> "e"

let k6 (i: Int) =
    (let r = rpair(i)
    in r.pair)

let u6 (i: Int) =
    match k6(i) with
        | (a, b) -> a + joined(b)

let k7 (i: Int) =
    (let r = rpairs(i)
    in r.pairs)

let u7 (i: Int) =
    match k7(i) with
        | (a, b) :: _ -> a + b
        | [] -> "e"

let k8 (i: Int) =
    (let r = ropt(i)
    in r.opt)

let u8 (i: Int) =
    match k8(i) with
        | Some(s) -> s
        | None -> "e"

let k9 (i: Int) =
    (let r = rec(i)
    in r.go)

let u9 (i: Int) = k9(i)(1)

let k10 (i: Int) =
    (let r = rgos(i)
    in r.gos)

let u10 (i: Int) =
    i
    |> k10
    |> all

let k11 (i: Int) =
    (let r = rdeep(i)
    in r.deep)

let u11 (i: Int) =
    (let q = k11(i)
    in q.run(4) + joined(q.dtags))

let k12 (i: Int) =
    (let r = rec(i)
    in
        let t = r.tags
        in t)

let u12 (i: Int) =
    i
    |> k12
    |> joined

let k13 (i: Int) =
    (let r = rec(i)
    in
        let t = r.name
        in t)

let u13 (i: Int) = k13(i)

let k14 (i: Int) =
    (let r = rec(i)
    in
        let q = r
        in q.tags)

let u14 (i: Int) =
    i
    |> k14
    |> joined

let k18 (i: Int) =
    (let r = rec(i)
    in r.name :: r.tags)

let u18 (i: Int) =
    i
    |> k18
    |> joined

let k19 (i: Int) =
    (let r = rec(i)
    in tx(i) :: r.tags)

let u19 (i: Int) =
    i
    |> k19
    |> joined

let k20 (i: Int) =
    (let r = rec(i)
    in [r.tags])

let u20 (i: Int) =
    match k20(i) with
        | t :: _ -> joined(t)
        | [] -> "e"

let k21 (i: Int) =
    (let r = rec(i)
    in Some(r.tags))

let u21 (i: Int) =
    match k21(i) with
        | Some(t) -> joined(t)
        | None -> "e"

let k22 (i: Int) =
    (let r = rec(i)
    in
        match r with
            | Rec { tags = t } -> t)

let u22 (i: Int) =
    i
    |> k22
    |> joined

let k23 (i: Int) =
    (let r = rec(i)
    in
        match r with
            | Rec { name = t } -> t)

let u23 (i: Int) = k23(i)

let k24 (i: Int) =
    match rec(i) with
        | Rec { tags = t } -> t

let u24 (i: Int) =
    i
    |> k24
    |> joined

let k25 (i: Int) =
    (let r = rec(i)
    in
        if i == 2
        then r.tags
        else [])

let u25 (i: Int) =
    i
    |> k25
    |> joined

let k26 (i: Int) =
    (let r = rec(i)
    in
        if i == 2
        then r.tags
        else [tx(i)])

let u26 (i: Int) =
    i
    |> k26
    |> joined

let k27 (i: Int) =
    (let r = rec(i)
    in
        if i == 2
        then r.name
        else tx(i))

let u27 (i: Int) = k27(i)

let k28 (i: Int) =
    (let r = rec(i)
    in
        if i == 2
        then r.go
        else mk(i))

let u28 (i: Int) = k28(i)(1)

let k29 (i: Int) =
    (let r = rin(i)
    in
        let q = r.inner
        in q.b)

let u29 (i: Int) =
    i
    |> k29
    |> joined

let k30 (i: Int) =
    (let r = rdeep(i)
    in
        let q = r.deep
        in q.dtags)

let u30 (i: Int) =
    i
    |> k30
    |> joined

let k31 (i: Int) =
    (let r = rdeep(i)
    in
        let q = r.deep
        in q.run)

let u31 (i: Int) = k31(i)(1)

let k32 (i: Int) =
    (let r = rec(i)
    in
        match r.tags with
            | _ :: t -> t
            | [] -> [])

let u32 (i: Int) =
    i
    |> k32
    |> joined

let k33 (i: Int) =
    (let r = rec(i)
    in
        match r.tags with
            | x :: _ -> x
            | [] -> "")

let u33 (i: Int) = k33(i)

let k34 (i: Int) =
    (let r = rgos(i)
    in
        match r.gos with
            | x :: _ -> x
            | [] -> mk(3))

let u34 (i: Int) = k34(i)(1)

let k35 (i: Int) =
    (let r = rpair(i)
    in
        match r.pair with
            | (x, _) -> x)

let u35 (i: Int) = k35(i)

let k36 (i: Int) =
    (let r = ropt(i)
    in
        match r.opt with
            | Some(x) -> x
            | None -> "")

let u36 (i: Int) = k36(i)

let k37 (i: Int) =
    (let r = rec(i)
    in (r, r.tags))

let u37 (i: Int) =
    match k37(i) with
        | (q, t) -> joined(t) + joined(q.tags) + q.go(1)

let k38 (i: Int) =
    (let r =
        if i == 2
        then rec(i)
        else rec(i + 5)
    in r.tags)

let u38 (i: Int) =
    i
    |> k38
    |> joined

let k39 (i: Int) =
    (let r =
        match i with
            | 2 -> rec(i)
            | _ -> rec(i + 5)
    in r.tags)

let u39 (i: Int) =
    i
    |> k39
    |> joined

let k40 (i: Int) =
    (let r = Deep(run = mk(i), dtags = [tx(i), tx(i + 1)])
    in r.dtags)

let u40 (i: Int) =
    i
    |> k40
    |> joined

let k41 (i: Int) =
    (let r = Deep(run = mk(i), dtags = [tx(i), tx(i + 1)])
    in r.run)

let u41 (i: Int) = k41(i)(1)

let k42 (i: Int) =
    (let r = Deep(run = mk(i), dtags = [tx(i), tx(i + 1)])
    in
        match r.dtags with
            | _ :: t -> t
            | [] -> [])

let u42 (i: Int) =
    i
    |> k42
    |> joined

let k43 (i: Int) =
    (let b = box(i)
    in
        match b with
            | Box(_, t, _) -> t)

let u43 (i: Int) =
    i
    |> k43
    |> joined

let k44 (i: Int) =
    (let b = box(i)
    in
        match b with
            | Box(_, _, n) -> n)

let u44 (i: Int) = k44(i)

let k45 (i: Int) =
    (let b = box(i)
    in
        match b with
            | Box(g, _, _) -> g)

let u45 (i: Int) = k45(i)(2)

let k46 (i: Int) =
    (let b = box(i)
    in
        match b with
            | Box(_, _ :: t, _) -> t
            | _ -> [])

let u46 (i: Int) =
    i
    |> k46
    |> joined

let k47 (i: Int) =
    (let r = rec(i)
    in
        let s = joined(r.tags)
        in r.tags)

let u47 (i: Int) =
    i
    |> k47
    |> joined

let k48 (i: Int) =
    (let r = rec(i)
    in
        let s = joined(r.tags) + r.name
        in s :: r.tags)

let u48 (i: Int) =
    i
    |> k48
    |> joined

let k49 (i: Int) =
    (let r = rec(i)
    in joined(r.tags) + r.name + r.go(1))

let u49 (i: Int) = k49(i)

let k50 (i: Int) =
    (let t =
        let r = rec(i)
        in r.tags
    in tx(i) :: t)

let u50 (i: Int) =
    i
    |> k50
    |> joined

let k51 (i: Int) =
    (let t =
        let r = rec(i)
        in r.tags
    in joined(t) + joined(t))

let u51 (i: Int) = k51(i)

let k52 (i: Int) =
    (let p = (mk(i), [tx(i), tx(i + 1)], tx(i + 2))
    in
        match p with
            | (_, t, _) -> t)

let u52 (i: Int) =
    i
    |> k52
    |> joined

let k53 (i: Int) =
    (let p = (mk(i), [tx(i), tx(i + 1)], tx(i + 2))
    in
        match p with
            | (_, _, n) -> n)

let u53 (i: Int) = k53(i)

let k54 (i: Int) =
    (let r = rec(i)
    in keepTail(r.tags))

let u54 (i: Int) =
    i
    |> k54
    |> joined

let k55 (i: Int) =
    (let r = rec(i)
    in same(r.tags))

let u55 (i: Int) =
    i
    |> k55
    |> joined

let k56 (i: Int) =
    (let r = rec(i)
    in same(r.go))

let u56 (i: Int) = k56(i)(1)

let k57 (i: Int) =
    (let r = rec(i)
    in
        let p = (r.tags, 1)
        in
            match p with
                | (t, _) -> t)

let u57 (i: Int) =
    i
    |> k57
    |> joined

let k58 (i: Int) =
    (let r =
        i
        |> rec
        |> same
    in r.tags)

let u58 (i: Int) =
    i
    |> k58
    |> joined

let k69 (i: Int) =
    (let r = rec(i)
    in
        let q =
            let z = rec(i + 1)
            in z.tags
        in
            if i == 3
            then q
            else r.tags)

let u69 (i: Int) =
    i
    |> k69
    |> joined

let k70 (i: Int) =
    (let r = rec(i)
    in
        let g = r.go
        in
            given (x: Int) -> g(x) + r.name)

let u70 (i: Int) = k70(i)(1)

let k71 (i: Int) =
    (let r = rec(i)
    in
        given (x: Int) -> joined(r.tags))

let u71 (i: Int) = k71(i)(1)

let k72 (i: Int) =
    (let r = rec(i)
    in r with name = tx(1))

let u72 (i: Int) =
    (let w = k72(i)
    in joined(w.tags) + w.go(2) + w.name)

let k73 (i: Int) =
    (let r = rec(i)
    in Deep(run = r.go, dtags = r.tags))

let u73 (i: Int) =
    (let w = k73(i)
    in joined(w.dtags) + w.run(2))

let k74 (i: Int) =
    (let r = rec(i)
    in
        r.go
        |> same
        |> same)

let u74 (i: Int) = k74(i)(1)

let k82 (i: Int) =
    (let r = rec(i)
    in
        let w = r with name = tx(1)
        in w.tags)

let u82 (i: Int) =
    i
    |> k82
    |> joined

let k83 (i: Int) =
    (let r = rec(i)
    in
        let w = r with tags = [tx(5)]
        in w.go)

let u83 (i: Int) = k83(i)(1)

let k84 (i: Int) =
    (let r = rec(i)
    in r with tags = tx(1) :: r.tags)

let u84 (i: Int) =
    (let w = k84(i)
    in joined(w.tags) + w.go(2) + w.name)

let k85 (i: Int) =
    (let r = rec(i)
    in
        3
        |> tx
        |> Box(r.go)(r.tags))

let u85 (i: Int) =
    match k85(i) with
        | Box(g, t, n) -> g(1) + joined(t) + n

let k86 (i: Int) =
    (let b = box(i)
    in
        match b with
            | Box(g, t, n) ->
                2
                |> tx
                |> Box(g)(tx(1) :: t))

let u86 (i: Int) =
    match k86(i) with
        | Box(g, t, n) -> g(1) + joined(t) + n

let recursive rows (us: List(Int -> Str)) (acc: Str) =
    match us with
        | [] -> acc
        | u :: rest -> rows(rest)(acc + u(2) + "," + u(3) + ";")

""
|> rows([u1, u2, u3, u4, u5, u6, u7, u8, u9, u10, u11, u12, u13, u14, u18, u19, u20, u21, u22, u23, u24, u25, u26, u27, u28, u29, u30, u31, u32, u33, u34, u35, u36, u37, u38, u39, u40, u41, u42, u43, u44, u45, u46, u47, u48, u49, u50, u51, u52, u53, u54, u55, u56, u57, u58, u69, u70, u71, u72, u73, u74, u82, u83, u84, u85, u86])
|> Ashes.IO.print
