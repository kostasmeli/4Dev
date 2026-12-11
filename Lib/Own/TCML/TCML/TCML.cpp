/* A Bison parser, made by GNU Bison 3.8.2.  */

/* Bison implementation for Yacc-like parsers in C

   Copyright (C) 1984, 1989-1990, 2000-2015, 2018-2021 Free Software Foundation,
   Inc.

   This program is free software: you can redistribute it and/or modify
   it under the terms of the GNU General Public License as published by
   the Free Software Foundation, either version 3 of the License, or
   (at your option) any later version.

   This program is distributed in the hope that it will be useful,
   but WITHOUT ANY WARRANTY; without even the implied warranty of
   MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
   GNU General Public License for more details.

   You should have received a copy of the GNU General Public License
   along with this program.  If not, see <https://www.gnu.org/licenses/>.  */

/* As a special exception, you may create a larger work that contains
   part or all of the Bison parser skeleton and distribute that work
   under terms of your choice, so long as that work isn't itself a
   parser generator using the skeleton or a modified version thereof
   as a parser skeleton.  Alternatively, if you modify or redistribute
   the parser skeleton itself, you may (at your option) remove this
   special exception, which will cause the skeleton and the resulting
   Bison output files to be licensed under the GNU General Public
   License without this special exception.

   This special exception was added by the Free Software Foundation in
   version 2.2 of Bison.  */

/* C LALR(1) parser skeleton written by Richard Stallman, by
   simplifying the original so-called "semantic" parser.  */

/* DO NOT RELY ON FEATURES THAT ARE NOT DOCUMENTED in the manual,
   especially those whose name start with YY_ or yy_.  They are
   private implementation details that can be changed or removed.  */

/* All symbols defined below should begin with yy or YY, to avoid
   infringing on user name space.  This should be done even for local
   variables, as they might otherwise be expanded by user macros.
   There are some unavoidable exceptions within include files to
   define necessary library symbols; they are noted "INFRINGES ON
   USER NAME SPACE" below.  */

/* Identify Bison output, and Bison version.  */
#define YYBISON 30802

/* Bison version string.  */
#define YYBISON_VERSION "3.8.2"

/* Skeleton name.  */
#define YYSKELETON_NAME "yacc.c"

/* Pure parsers.  */
#define YYPURE 0

/* Push parsers.  */
#define YYPUSH 0

/* Pull parsers.  */
#define YYPULL 1

/* Substitute the type names.  */
#define YYSTYPE         TCMLSTYPE
/* Substitute the variable and function names.  */
#define yyparse         TCMLparse
#define yylex           TCMLlex
#define yyerror         TCMLerror
#define yydebug         TCMLdebug
#define yynerrs         TCMLnerrs
#define yylval          TCMLlval
#define yychar          TCMLchar

/* First part of user prologue.  */
#line 2 "TCML.y"

#include "cinterf.h"
#include <stdio.h>

#include <string.h>

/* The error token enumerator is already named TCMLerror, so the error function needs another name. */
#undef yyerror
#define yyerror TCMLsyntaxerror
extern int TCMLsyntaxerror(char* s);
extern int TCMLlex();

extern int tcml_attr;
extern unsigned char tcml_type;
extern char tcml_identifier[MAX_TCML_SYMBOL];

#ifdef _DEBUG
	#define TCML_TRACE				printf
#else
	#define TCML_TRACE				//
#endif

#line 102 "TCML.cpp"

# ifndef YY_CAST
#  ifdef __cplusplus
#   define YY_CAST(Type, Val) static_cast<Type> (Val)
#   define YY_REINTERPRET_CAST(Type, Val) reinterpret_cast<Type> (Val)
#  else
#   define YY_CAST(Type, Val) ((Type) (Val))
#   define YY_REINTERPRET_CAST(Type, Val) ((Type) (Val))
#  endif
# endif
# ifndef YY_NULLPTR
#  if defined __cplusplus
#   if 201103L <= __cplusplus
#    define YY_NULLPTR nullptr
#   else
#    define YY_NULLPTR 0
#   endif
#  else
#   define YY_NULLPTR ((void*)0)
#  endif
# endif

#include "TCML.cpp.h"
/* Symbol kind.  */
enum yysymbol_kind_t
{
  YYSYMBOL_YYEMPTY = -2,
  YYSYMBOL_YYEOF = 0,                      /* "end of file"  */
  YYSYMBOL_YYerror = 1,                    /* error  */
  YYSYMBOL_YYUNDEF = 2,                    /* "invalid token"  */
  YYSYMBOL_STRING = 3,                     /* STRING  */
  YYSYMBOL_INT_NUM = 4,                    /* INT_NUM  */
  YYSYMBOL_BRACKET_OPEN = 5,               /* BRACKET_OPEN  */
  YYSYMBOL_BRACKET_CLOSE = 6,              /* BRACKET_CLOSE  */
  YYSYMBOL_SLASH = 7,                      /* SLASH  */
  YYSYMBOL_IDENTIFIER = 8,                 /* IDENTIFIER  */
  YYSYMBOL_SET = 9,                        /* SET  */
  YYSYMBOL_TCML = 10,                      /* TCML  */
  YYSYMBOL_HEAD = 11,                      /* HEAD  */
  YYSYMBOL_FRAME = 12,                     /* FRAME  */
  YYSYMBOL_COMPONENT = 13,                 /* COMPONENT  */
  YYSYMBOL_BUTTON = 14,                    /* BUTTON  */
  YYSYMBOL_SCROLL = 15,                    /* SCROLL  */
  YYSYMBOL_EDIT = 16,                      /* EDIT  */
  YYSYMBOL_LIST = 17,                      /* LIST  */
  YYSYMBOL_COMBO = 18,                     /* COMBO  */
  YYSYMBOL_TAB = 19,                       /* TAB  */
  YYSYMBOL_TABCTRL = 20,                   /* TABCTRL  */
  YYSYMBOL_GAUGE = 21,                     /* GAUGE  */
  YYSYMBOL_IMAGELIST = 22,                 /* IMAGELIST  */
  YYSYMBOL_METER = 23,                     /* METER  */
  YYSYMBOL_DEFINE = 24,                    /* DEFINE  */
  YYSYMBOL_FONT = 25,                      /* FONT  */
  YYSYMBOL_TIPFONT = 26,                   /* TIPFONT  */
  YYSYMBOL_COLOR = 27,                     /* COLOR  */
  YYSYMBOL_ESCAPEMENT = 28,                /* ESCAPEMENT  */
  YYSYMBOL_ORIENTATION = 29,               /* ORIENTATION  */
  YYSYMBOL_WEIGHT = 30,                    /* WEIGHT  */
  YYSYMBOL_ITALIC = 31,                    /* ITALIC  */
  YYSYMBOL_UNDERLINE = 32,                 /* UNDERLINE  */
  YYSYMBOL_STRIKEOUT = 33,                 /* STRIKEOUT  */
  YYSYMBOL_CHARSET = 34,                   /* CHARSET  */
  YYSYMBOL_OUTPRECISION = 35,              /* OUTPRECISION  */
  YYSYMBOL_CLIPPRECISION = 36,             /* CLIPPRECISION  */
  YYSYMBOL_QUALITY = 37,                   /* QUALITY  */
  YYSYMBOL_PITCHANDFAMILY = 38,            /* PITCHANDFAMILY  */
  YYSYMBOL_FACENAME = 39,                  /* FACENAME  */
  YYSYMBOL_FACECLR = 40,                   /* FACECLR  */
  YYSYMBOL_ID = 41,                        /* ID  */
  YYSYMBOL_LCLICK = 42,                    /* LCLICK  */
  YYSYMBOL_RCLICK = 43,                    /* RCLICK  */
  YYSYMBOL_DBLCLICK = 44,                  /* DBLCLICK  */
  YYSYMBOL_LINEUP = 45,                    /* LINEUP  */
  YYSYMBOL_LINEDOWN = 46,                  /* LINEDOWN  */
  YYSYMBOL_VSCROLL = 47,                   /* VSCROLL  */
  YYSYMBOL_HSCROLL = 48,                   /* HSCROLL  */
  YYSYMBOL_SELCHANGE = 49,                 /* SELCHANGE  */
  YYSYMBOL_TABACTIVE = 50,                 /* TABACTIVE  */
  YYSYMBOL_ENTER = 51,                     /* ENTER  */
  YYSYMBOL_ESC = 52,                       /* ESC  */
  YYSYMBOL_TEXT_DEF = 53,                  /* TEXT_DEF  */
  YYSYMBOL_SOUND = 54,                     /* SOUND  */
  YYSYMBOL_HMARGINE = 55,                  /* HMARGINE  */
  YYSYMBOL_VMARGINE = 56,                  /* VMARGINE  */
  YYSYMBOL_POSX = 57,                      /* POSX  */
  YYSYMBOL_POSY = 58,                      /* POSY  */
  YYSYMBOL_WIDTH = 59,                     /* WIDTH  */
  YYSYMBOL_HEIGHT = 60,                    /* HEIGHT  */
  YYSYMBOL_DEFAULT = 61,                   /* DEFAULT  */
  YYSYMBOL_DISABLE = 62,                   /* DISABLE  */
  YYSYMBOL_ENABLE = 63,                    /* ENABLE  */
  YYSYMBOL_ALIGN = 64,                     /* ALIGN  */
  YYSYMBOL_BLT = 65,                       /* BLT  */
  YYSYMBOL_DOWN = 66,                      /* DOWN  */
  YYSYMBOL_UP = 67,                        /* UP  */
  YYSYMBOL_HOVER = 68,                     /* HOVER  */
  YYSYMBOL_UPLEFT = 69,                    /* UPLEFT  */
  YYSYMBOL_DOWNRIGHT = 70,                 /* DOWNRIGHT  */
  YYSYMBOL_BAR = 71,                       /* BAR  */
  YYSYMBOL_CARET = 72,                     /* CARET  */
  YYSYMBOL_ITEM = 73,                      /* ITEM  */
  YYSYMBOL_VERTICAL = 74,                  /* VERTICAL  */
  YYSYMBOL_DROP = 75,                      /* DROP  */
  YYSYMBOL_DOWNLIST = 76,                  /* DOWNLIST  */
  YYSYMBOL_BTNTAB = 77,                    /* BTNTAB  */
  YYSYMBOL_SUPER = 78,                     /* SUPER  */
  YYSYMBOL_SUB = 79,                       /* SUB  */
  YYSYMBOL_SUPERLEVEL = 80,                /* SUPERLEVEL  */
  YYSYMBOL_TOOLTIP = 81,                   /* TOOLTIP  */
  YYSYMBOL_PASSWORD = 82,                  /* PASSWORD  */
  YYSYMBOL_STATEBUTTON = 83,               /* STATEBUTTON  */
  YYSYMBOL_TEST = 84,                      /* TEST  */
  YYSYMBOL_YYACCEPT = 85,                  /* $accept  */
  YYSYMBOL_value = 86,                     /* value  */
  YYSYMBOL_identifier = 87,                /* identifier  */
  YYSYMBOL_font_def_start = 88,            /* font_def_start  */
  YYSYMBOL_font_attr = 89,                 /* font_attr  */
  YYSYMBOL_set_font_attr = 90,             /* set_font_attr  */
  YYSYMBOL_set_font_attr_list = 91,        /* set_font_attr_list  */
  YYSYMBOL_font_def = 92,                  /* font_def  */
  YYSYMBOL_definition = 93,                /* definition  */
  YYSYMBOL_definition_list = 94,           /* definition_list  */
  YYSYMBOL_start_header = 95,              /* start_header  */
  YYSYMBOL_end_header = 96,                /* end_header  */
  YYSYMBOL_header = 97,                    /* header  */
  YYSYMBOL_attr = 98,                      /* attr  */
  YYSYMBOL_set_attr = 99,                  /* set_attr  */
  YYSYMBOL_set_attr_list = 100,            /* set_attr_list  */
  YYSYMBOL_component_type = 101,           /* component_type  */
  YYSYMBOL_start_component_sign = 102,     /* start_component_sign  */
  YYSYMBOL_start_component = 103,          /* start_component  */
  YYSYMBOL_end_component_sign = 104,       /* end_component_sign  */
  YYSYMBOL_end_component = 105,            /* end_component  */
  YYSYMBOL_component_def = 106,            /* component_def  */
  YYSYMBOL_component_def_list = 107,       /* component_def_list  */
  YYSYMBOL_start_frame_sign = 108,         /* start_frame_sign  */
  YYSYMBOL_start_frame = 109,              /* start_frame  */
  YYSYMBOL_end_frame = 110,                /* end_frame  */
  YYSYMBOL_frame_def = 111,                /* frame_def  */
  YYSYMBOL_start_tcml = 112,               /* start_tcml  */
  YYSYMBOL_end_tcml = 113,                 /* end_tcml  */
  YYSYMBOL_frame_def_list = 114,           /* frame_def_list  */
  YYSYMBOL_root = 115                      /* root  */
};
typedef enum yysymbol_kind_t yysymbol_kind_t;




#ifdef short
# undef short
#endif

/* On compilers that do not define __PTRDIFF_MAX__ etc., make sure
   <limits.h> and (if available) <stdint.h> are included
   so that the code can choose integer types of a good width.  */

#ifndef __PTRDIFF_MAX__
# include <limits.h> /* INFRINGES ON USER NAME SPACE */
# if defined __STDC_VERSION__ && 199901 <= __STDC_VERSION__
#  include <stdint.h> /* INFRINGES ON USER NAME SPACE */
#  define YY_STDINT_H
# endif
#endif

/* Narrow types that promote to a signed type and that can represent a
   signed or unsigned integer of at least N bits.  In tables they can
   save space and decrease cache pressure.  Promoting to a signed type
   helps avoid bugs in integer arithmetic.  */

#ifdef __INT_LEAST8_MAX__
typedef __INT_LEAST8_TYPE__ yytype_int8;
#elif defined YY_STDINT_H
typedef int_least8_t yytype_int8;
#else
typedef signed char yytype_int8;
#endif

#ifdef __INT_LEAST16_MAX__
typedef __INT_LEAST16_TYPE__ yytype_int16;
#elif defined YY_STDINT_H
typedef int_least16_t yytype_int16;
#else
typedef short yytype_int16;
#endif

/* Work around bug in HP-UX 11.23, which defines these macros
   incorrectly for preprocessor constants.  This workaround can likely
   be removed in 2023, as HPE has promised support for HP-UX 11.23
   (aka HP-UX 11i v2) only through the end of 2022; see Table 2 of
   <https://h20195.www2.hpe.com/V2/getpdf.aspx/4AA4-7673ENW.pdf>.  */
#ifdef __hpux
# undef UINT_LEAST8_MAX
# undef UINT_LEAST16_MAX
# define UINT_LEAST8_MAX 255
# define UINT_LEAST16_MAX 65535
#endif

#if defined __UINT_LEAST8_MAX__ && __UINT_LEAST8_MAX__ <= __INT_MAX__
typedef __UINT_LEAST8_TYPE__ yytype_uint8;
#elif (!defined __UINT_LEAST8_MAX__ && defined YY_STDINT_H \
       && UINT_LEAST8_MAX <= INT_MAX)
typedef uint_least8_t yytype_uint8;
#elif !defined __UINT_LEAST8_MAX__ && UCHAR_MAX <= INT_MAX
typedef unsigned char yytype_uint8;
#else
typedef short yytype_uint8;
#endif

#if defined __UINT_LEAST16_MAX__ && __UINT_LEAST16_MAX__ <= __INT_MAX__
typedef __UINT_LEAST16_TYPE__ yytype_uint16;
#elif (!defined __UINT_LEAST16_MAX__ && defined YY_STDINT_H \
       && UINT_LEAST16_MAX <= INT_MAX)
typedef uint_least16_t yytype_uint16;
#elif !defined __UINT_LEAST16_MAX__ && USHRT_MAX <= INT_MAX
typedef unsigned short yytype_uint16;
#else
typedef int yytype_uint16;
#endif

#ifndef YYPTRDIFF_T
# if defined __PTRDIFF_TYPE__ && defined __PTRDIFF_MAX__
#  define YYPTRDIFF_T __PTRDIFF_TYPE__
#  define YYPTRDIFF_MAXIMUM __PTRDIFF_MAX__
# elif defined PTRDIFF_MAX
#  ifndef ptrdiff_t
#   include <stddef.h> /* INFRINGES ON USER NAME SPACE */
#  endif
#  define YYPTRDIFF_T ptrdiff_t
#  define YYPTRDIFF_MAXIMUM PTRDIFF_MAX
# elif defined _MSC_VER
   /* MSVC defines neither __PTRDIFF_MAX__ nor PTRDIFF_MAX -- the latter lives
      in <stdint.h>, which is included above only for C99 and later, and MSVC
      reports __STDC_VERSION__ only under /std:c11 or later.  ptrdiff_t is 64
      bits on 64-bit Windows, so the 'long' fallback below would truncate it
      and every x64 build would warn C4244.  <stddef.h> is enough here;
      reaching for <stdint.h> instead would redefine the integer limits a
      generated flex scanner declares when both files meet in one translation
      unit.  */
#  ifndef ptrdiff_t
#   include <stddef.h> /* INFRINGES ON USER NAME SPACE */
#  endif
#  define YYPTRDIFF_T ptrdiff_t
#  ifdef _WIN64
#   define YYPTRDIFF_MAXIMUM LLONG_MAX
#  else
#   define YYPTRDIFF_MAXIMUM INT_MAX
#  endif
# else
#  define YYPTRDIFF_T long
#  define YYPTRDIFF_MAXIMUM LONG_MAX
# endif
#endif

#ifndef YYSIZE_T
# ifdef __SIZE_TYPE__
#  define YYSIZE_T __SIZE_TYPE__
# elif defined size_t
#  define YYSIZE_T size_t
# elif defined __STDC_VERSION__ && 199901 <= __STDC_VERSION__
#  include <stddef.h> /* INFRINGES ON USER NAME SPACE */
#  define YYSIZE_T size_t
# else
#  define YYSIZE_T unsigned
# endif
#endif

#define YYSIZE_MAXIMUM                                  \
  YY_CAST (YYPTRDIFF_T,                                 \
           (YYPTRDIFF_MAXIMUM < YY_CAST (YYSIZE_T, -1)  \
            ? YYPTRDIFF_MAXIMUM                         \
            : YY_CAST (YYSIZE_T, -1)))

#define YYSIZEOF(X) YY_CAST (YYPTRDIFF_T, sizeof (X))


/* Stored state numbers (used for stacks). */
typedef yytype_uint8 yy_state_t;

/* State numbers in computations.  */
typedef int yy_state_fast_t;

#ifndef YY_
# if defined YYENABLE_NLS && YYENABLE_NLS
#  if ENABLE_NLS
#   include <libintl.h> /* INFRINGES ON USER NAME SPACE */
#   define YY_(Msgid) dgettext ("bison-runtime", Msgid)
#  endif
# endif
# ifndef YY_
#  define YY_(Msgid) Msgid
# endif
#endif


#ifndef YY_ATTRIBUTE_PURE
# if defined __GNUC__ && 2 < __GNUC__ + (96 <= __GNUC_MINOR__)
#  define YY_ATTRIBUTE_PURE __attribute__ ((__pure__))
# else
#  define YY_ATTRIBUTE_PURE
# endif
#endif

#ifndef YY_ATTRIBUTE_UNUSED
# if defined __GNUC__ && 2 < __GNUC__ + (7 <= __GNUC_MINOR__)
#  define YY_ATTRIBUTE_UNUSED __attribute__ ((__unused__))
# else
#  define YY_ATTRIBUTE_UNUSED
# endif
#endif

/* Suppress unused-variable warnings by "using" E.  */
#if ! defined lint || defined __GNUC__
# define YY_USE(E) ((void) (E))
#else
# define YY_USE(E) /* empty */
#endif

/* Suppress an incorrect diagnostic about yylval being uninitialized.  */
#if defined __GNUC__ && ! defined __ICC && 406 <= __GNUC__ * 100 + __GNUC_MINOR__
# if __GNUC__ * 100 + __GNUC_MINOR__ < 407
#  define YY_IGNORE_MAYBE_UNINITIALIZED_BEGIN                           \
    _Pragma ("GCC diagnostic push")                                     \
    _Pragma ("GCC diagnostic ignored \"-Wuninitialized\"")
# else
#  define YY_IGNORE_MAYBE_UNINITIALIZED_BEGIN                           \
    _Pragma ("GCC diagnostic push")                                     \
    _Pragma ("GCC diagnostic ignored \"-Wuninitialized\"")              \
    _Pragma ("GCC diagnostic ignored \"-Wmaybe-uninitialized\"")
# endif
# define YY_IGNORE_MAYBE_UNINITIALIZED_END      \
    _Pragma ("GCC diagnostic pop")
#else
# define YY_INITIAL_VALUE(Value) Value
#endif
#ifndef YY_IGNORE_MAYBE_UNINITIALIZED_BEGIN
# define YY_IGNORE_MAYBE_UNINITIALIZED_BEGIN
# define YY_IGNORE_MAYBE_UNINITIALIZED_END
#endif
#ifndef YY_INITIAL_VALUE
# define YY_INITIAL_VALUE(Value) /* Nothing. */
#endif

#if defined __cplusplus && defined __GNUC__ && ! defined __ICC && 6 <= __GNUC__
# define YY_IGNORE_USELESS_CAST_BEGIN                          \
    _Pragma ("GCC diagnostic push")                            \
    _Pragma ("GCC diagnostic ignored \"-Wuseless-cast\"")
# define YY_IGNORE_USELESS_CAST_END            \
    _Pragma ("GCC diagnostic pop")
#endif
#ifndef YY_IGNORE_USELESS_CAST_BEGIN
# define YY_IGNORE_USELESS_CAST_BEGIN
# define YY_IGNORE_USELESS_CAST_END
#endif


#define YY_ASSERT(E) ((void) (0 && (E)))

#if !defined yyoverflow

/* The parser invokes alloca or malloc; define the necessary symbols.  */

# ifdef YYSTACK_USE_ALLOCA
#  if YYSTACK_USE_ALLOCA
#   ifdef __GNUC__
#    define YYSTACK_ALLOC __builtin_alloca
#   elif defined __BUILTIN_VA_ARG_INCR
#    include <alloca.h> /* INFRINGES ON USER NAME SPACE */
#   elif defined _AIX
#    define YYSTACK_ALLOC __alloca
#   elif defined _MSC_VER
#    include <malloc.h> /* INFRINGES ON USER NAME SPACE */
#    define alloca _alloca
#   else
#    define YYSTACK_ALLOC alloca
#    if ! defined _ALLOCA_H && ! defined EXIT_SUCCESS
#     include <stdlib.h> /* INFRINGES ON USER NAME SPACE */
      /* Use EXIT_SUCCESS as a witness for stdlib.h.  */
#     ifndef EXIT_SUCCESS
#      define EXIT_SUCCESS 0
#     endif
#    endif
#   endif
#  endif
# endif

# ifdef YYSTACK_ALLOC
   /* Pacify GCC's 'empty if-body' warning.  */
#  define YYSTACK_FREE(Ptr) do { /* empty */; } while (0)
#  ifndef YYSTACK_ALLOC_MAXIMUM
    /* The OS might guarantee only one guard page at the bottom of the stack,
       and a page size can be as small as 4096 bytes.  So we cannot safely
       invoke alloca (N) if N exceeds 4096.  Use a slightly smaller number
       to allow for a few compiler-allocated temporary stack slots.  */
#   define YYSTACK_ALLOC_MAXIMUM 4032 /* reasonable circa 2006 */
#  endif
# else
#  define YYSTACK_ALLOC YYMALLOC
#  define YYSTACK_FREE YYFREE
#  ifndef YYSTACK_ALLOC_MAXIMUM
#   define YYSTACK_ALLOC_MAXIMUM YYSIZE_MAXIMUM
#  endif
#  if (defined __cplusplus && ! defined EXIT_SUCCESS \
       && ! ((defined YYMALLOC || defined malloc) \
             && (defined YYFREE || defined free)))
#   include <stdlib.h> /* INFRINGES ON USER NAME SPACE */
#   ifndef EXIT_SUCCESS
#    define EXIT_SUCCESS 0
#   endif
#  endif
#  ifndef YYMALLOC
#   define YYMALLOC malloc
#   if ! defined malloc && ! defined EXIT_SUCCESS
void *malloc (YYSIZE_T); /* INFRINGES ON USER NAME SPACE */
#   endif
#  endif
#  ifndef YYFREE
#   define YYFREE free
#   if ! defined free && ! defined EXIT_SUCCESS
void free (void *); /* INFRINGES ON USER NAME SPACE */
#   endif
#  endif
# endif
#endif /* !defined yyoverflow */

#if (! defined yyoverflow \
     && (! defined __cplusplus \
         || (defined TCMLSTYPE_IS_TRIVIAL && TCMLSTYPE_IS_TRIVIAL)))

/* A type that is properly aligned for any stack member.  */
union yyalloc
{
  yy_state_t yyss_alloc;
  YYSTYPE yyvs_alloc;
};

/* The size of the maximum gap between one aligned stack and the next.  */
# define YYSTACK_GAP_MAXIMUM (YYSIZEOF (union yyalloc) - 1)

/* The size of an array large to enough to hold all stacks, each with
   N elements.  */
# define YYSTACK_BYTES(N) \
     ((N) * (YYSIZEOF (yy_state_t) + YYSIZEOF (YYSTYPE)) \
      + YYSTACK_GAP_MAXIMUM)

# define YYCOPY_NEEDED 1

/* Relocate STACK from its old location to the new one.  The
   local variables YYSIZE and YYSTACKSIZE give the old and new number of
   elements in the stack, and YYPTR gives the new location of the
   stack.  Advance YYPTR to a properly aligned location for the next
   stack.  */
# define YYSTACK_RELOCATE(Stack_alloc, Stack)                           \
    do                                                                  \
      {                                                                 \
        YYPTRDIFF_T yynewbytes;                                         \
        YYCOPY (&yyptr->Stack_alloc, Stack, yysize);                    \
        Stack = &yyptr->Stack_alloc;                                    \
        yynewbytes = yystacksize * YYSIZEOF (*Stack) + YYSTACK_GAP_MAXIMUM; \
        yyptr += yynewbytes / YYSIZEOF (*yyptr);                        \
      }                                                                 \
    while (0)

#endif

#if defined YYCOPY_NEEDED && YYCOPY_NEEDED
/* Copy COUNT objects from SRC to DST.  The source and destination do
   not overlap.  */
# ifndef YYCOPY
#  if defined __GNUC__ && 1 < __GNUC__
#   define YYCOPY(Dst, Src, Count) \
      __builtin_memcpy (Dst, Src, YY_CAST (YYSIZE_T, (Count)) * sizeof (*(Src)))
#  else
#   define YYCOPY(Dst, Src, Count)              \
      do                                        \
        {                                       \
          YYPTRDIFF_T yyi;                      \
          for (yyi = 0; yyi < (Count); yyi++)   \
            (Dst)[yyi] = (Src)[yyi];            \
        }                                       \
      while (0)
#  endif
# endif
#endif /* !YYCOPY_NEEDED */

/* YYFINAL -- State number of the termination state.  */
#define YYFINAL  8
/* YYLAST -- Last index in YYTABLE.  */
#define YYLAST   370

/* YYNTOKENS -- Number of terminals.  */
#define YYNTOKENS  85
/* YYNNTS -- Number of nonterminals.  */
#define YYNNTS  31
/* YYNRULES -- Number of rules.  */
#define YYNRULES  112
/* YYNSTATES -- Number of states.  */
#define YYNSTATES  155

/* YYMAXUTOK -- Last valid token kind.  */
#define YYMAXUTOK   339


/* YYTRANSLATE(TOKEN-NUM) -- Symbol number corresponding to TOKEN-NUM
   as returned by yylex, with out-of-bounds checking.  */
#define YYTRANSLATE(YYX)                                \
  (0 <= (YYX) && (YYX) <= YYMAXUTOK                     \
   ? YY_CAST (yysymbol_kind_t, yytranslate[YYX])        \
   : YYSYMBOL_YYUNDEF)

/* YYTRANSLATE[TOKEN-NUM] -- Symbol number corresponding to TOKEN-NUM
   as returned by yylex.  */
static const yytype_int8 yytranslate[] =
{
       0,     2,     2,     2,     2,     2,     2,     2,     2,     2,
       2,     2,     2,     2,     2,     2,     2,     2,     2,     2,
       2,     2,     2,     2,     2,     2,     2,     2,     2,     2,
       2,     2,     2,     2,     2,     2,     2,     2,     2,     2,
       2,     2,     2,     2,     2,     2,     2,     2,     2,     2,
       2,     2,     2,     2,     2,     2,     2,     2,     2,     2,
       2,     2,     2,     2,     2,     2,     2,     2,     2,     2,
       2,     2,     2,     2,     2,     2,     2,     2,     2,     2,
       2,     2,     2,     2,     2,     2,     2,     2,     2,     2,
       2,     2,     2,     2,     2,     2,     2,     2,     2,     2,
       2,     2,     2,     2,     2,     2,     2,     2,     2,     2,
       2,     2,     2,     2,     2,     2,     2,     2,     2,     2,
       2,     2,     2,     2,     2,     2,     2,     2,     2,     2,
       2,     2,     2,     2,     2,     2,     2,     2,     2,     2,
       2,     2,     2,     2,     2,     2,     2,     2,     2,     2,
       2,     2,     2,     2,     2,     2,     2,     2,     2,     2,
       2,     2,     2,     2,     2,     2,     2,     2,     2,     2,
       2,     2,     2,     2,     2,     2,     2,     2,     2,     2,
       2,     2,     2,     2,     2,     2,     2,     2,     2,     2,
       2,     2,     2,     2,     2,     2,     2,     2,     2,     2,
       2,     2,     2,     2,     2,     2,     2,     2,     2,     2,
       2,     2,     2,     2,     2,     2,     2,     2,     2,     2,
       2,     2,     2,     2,     2,     2,     2,     2,     2,     2,
       2,     2,     2,     2,     2,     2,     2,     2,     2,     2,
       2,     2,     2,     2,     2,     2,     2,     2,     2,     2,
       2,     2,     2,     2,     2,     2,     1,     2,     3,     4,
       5,     6,     7,     8,     9,    10,    11,    12,    13,    14,
      15,    16,    17,    18,    19,    20,    21,    22,    23,    24,
      25,    26,    27,    28,    29,    30,    31,    32,    33,    34,
      35,    36,    37,    38,    39,    40,    41,    42,    43,    44,
      45,    46,    47,    48,    49,    50,    51,    52,    53,    54,
      55,    56,    57,    58,    59,    60,    61,    62,    63,    64,
      65,    66,    67,    68,    69,    70,    71,    72,    73,    74,
      75,    76,    77,    78,    79,    80,    81,    82,    83,    84
};

#if TCMLDEBUG
/* YYRLINE[YYN] -- Source line where rule number YYN was defined.  */
static const yytype_int16 yyrline[] =
{
       0,    64,    64,    68,    73,    82,    87,    91,    95,    99,
     103,   107,   111,   115,   119,   123,   127,   131,   135,   139,
     143,   147,   152,   160,   163,   167,   172,   177,   182,   186,
     191,   196,   201,   206,   211,   215,   219,   223,   227,   231,
     235,   239,   243,   247,   251,   255,   260,   265,   270,   275,
     280,   285,   290,   295,   300,   305,   310,   315,   320,   325,
     330,   335,   340,   345,   350,   355,   360,   366,   371,   376,
     381,   386,   391,   396,   401,   406,   411,   416,   421,   426,
     432,   449,   453,   458,   463,   468,   473,   478,   483,   488,
     493,   498,   503,   509,   519,   523,   528,   538,   543,   547,
     552,   556,   561,   571,   575,   580,   586,   590,   595,   600,
     605,   609,   614
};
#endif

/** Accessing symbol of state STATE.  */
#define YY_ACCESSING_SYMBOL(State) YY_CAST (yysymbol_kind_t, yystos[State])

#if TCMLDEBUG || 0
/* The user-facing name of the symbol whose (internal) number is
   YYSYMBOL.  No bounds checking.  */
static const char *yysymbol_name (yysymbol_kind_t yysymbol) YY_ATTRIBUTE_UNUSED;

/* YYTNAME[SYMBOL-NUM] -- String name of the symbol SYMBOL-NUM.
   First, the terminals, then, starting at YYNTOKENS, nonterminals.  */
static const char *const yytname[] =
{
  "\"end of file\"", "error", "\"invalid token\"", "STRING", "INT_NUM",
  "BRACKET_OPEN", "BRACKET_CLOSE", "SLASH", "IDENTIFIER", "SET", "TCML",
  "HEAD", "FRAME", "COMPONENT", "BUTTON", "SCROLL", "EDIT", "LIST",
  "COMBO", "TAB", "TABCTRL", "GAUGE", "IMAGELIST", "METER", "DEFINE",
  "FONT", "TIPFONT", "COLOR", "ESCAPEMENT", "ORIENTATION", "WEIGHT",
  "ITALIC", "UNDERLINE", "STRIKEOUT", "CHARSET", "OUTPRECISION",
  "CLIPPRECISION", "QUALITY", "PITCHANDFAMILY", "FACENAME", "FACECLR",
  "ID", "LCLICK", "RCLICK", "DBLCLICK", "LINEUP", "LINEDOWN", "VSCROLL",
  "HSCROLL", "SELCHANGE", "TABACTIVE", "ENTER", "ESC", "TEXT_DEF", "SOUND",
  "HMARGINE", "VMARGINE", "POSX", "POSY", "WIDTH", "HEIGHT", "DEFAULT",
  "DISABLE", "ENABLE", "ALIGN", "BLT", "DOWN", "UP", "HOVER", "UPLEFT",
  "DOWNRIGHT", "BAR", "CARET", "ITEM", "VERTICAL", "DROP", "DOWNLIST",
  "BTNTAB", "SUPER", "SUB", "SUPERLEVEL", "TOOLTIP", "PASSWORD",
  "STATEBUTTON", "TEST", "$accept", "value", "identifier",
  "font_def_start", "font_attr", "set_font_attr", "set_font_attr_list",
  "font_def", "definition", "definition_list", "start_header",
  "end_header", "header", "attr", "set_attr", "set_attr_list",
  "component_type", "start_component_sign", "start_component",
  "end_component_sign", "end_component", "component_def",
  "component_def_list", "start_frame_sign", "start_frame", "end_frame",
  "frame_def", "start_tcml", "end_tcml", "frame_def_list", "root", YY_NULLPTR
};

static const char *
yysymbol_name (yysymbol_kind_t yysymbol)
{
  return yytname[yysymbol];
}
#endif

#define YYPACT_NINF (-33)

#define yypact_value_is_default(Yyn) \
  ((Yyn) == YYPACT_NINF)

#define YYTABLE_NINF (-1)

#define yytable_value_is_error(Yyn) \
  0

/* YYPACT[STATE-NUM] -- Index in YYTABLE of the portion describing
   STATE-NUM.  */
static const yytype_int16 yypact[] =
{
      13,    15,    21,    27,    22,    18,    25,    26,   -33,   -33,
      28,    -9,   -27,   -33,   -33,    78,    79,    -6,    91,   -33,
      92,   -33,    95,   -33,   -33,   -33,   -33,   -33,   -33,   -33,
     -33,   -33,   -33,   -33,   -33,   -33,   -33,   -33,   -33,   -33,
      97,   -33,   310,    77,   -33,   -33,   -33,   -33,   -33,   -33,
     -33,   -33,   -33,   -33,   -33,   -33,   -33,   -33,   -33,   -33,
     -33,   -33,   -33,   -33,   -33,   -33,   -33,   -33,   -33,   -33,
     -33,   -33,   -33,   -33,   -33,   -33,   -33,   -33,   -33,   -33,
     -33,   -33,   -33,   -33,   -33,   -33,   -33,   -33,   -33,   -33,
     -33,   -33,   -33,   -33,   -33,    98,   -33,    73,   153,   152,
      99,   -33,    91,   -33,    10,   -33,   -33,   -33,   100,    20,
     -33,   -33,   148,    20,   -33,   -33,    96,   -33,   -33,   -33,
     -33,   -33,   -33,   -33,   -33,   -33,   -33,   -33,   -33,   231,
     232,   104,   -33,    99,   -33,   -33,   101,    20,   -33,   -33,
     -33,   155,   -33,   156,   -33,    72,   -33,   -33,   157,   158,
     -33,   -33,   -33,   -33,   -33
};

/* YYDEFACT[STATE-NUM] -- Default reduction number in state STATE-NUM.
   Performed when YYTABLE does not specify something else to do.  Zero
   means the default is an error.  */
static const yytype_int8 yydefact[] =
{
       0,     0,     0,     0,     0,     0,     0,     0,     1,   108,
       0,     0,     0,    27,    28,     0,     0,     0,     0,   110,
       0,    30,     0,     5,    10,    11,    12,    13,    14,    15,
      16,    17,    18,    19,    20,     9,    21,     6,     8,     7,
       0,    23,     0,     0,    29,    32,   102,   104,    70,    71,
      72,    33,    34,    35,    36,    37,    38,    39,    40,    41,
      42,    43,    44,    45,    46,    47,    48,    49,    50,    51,
      52,    53,    54,    55,    56,    57,    58,    59,    60,    61,
      62,    63,    64,    65,    66,    67,    68,    69,    73,    74,
      75,    76,    77,    78,    79,     0,    81,     0,     0,     0,
       0,   100,     0,   107,     0,   111,   112,     4,     0,     0,
      25,    24,     0,     0,   103,    82,     0,    83,    84,    85,
      86,    87,    88,    89,    90,    92,    91,    93,    95,     0,
       0,     0,    99,     0,   101,   106,     0,     0,     2,     3,
      22,     0,    80,     0,    94,     0,    97,    98,     0,     0,
      31,   105,    96,   109,    26
};

/* YYPGOTO[NTERM-NUM].  */
static const yytype_int16 yypgoto[] =
{
     -33,   -32,   -33,   -33,   -33,   123,   -33,   -33,   165,   -33,
     -33,   -33,   -33,   -33,   -17,    82,    37,   -33,   -33,   -33,
      39,   -20,    83,   -33,   -33,    84,   164,   -33,   -33,   -33,
     -33
};

/* YYDEFGOTO[NTERM-NUM].  */
static const yytype_uint8 yydefgoto[] =
{
       0,   140,   108,    12,    40,    41,    42,    13,    14,    15,
       6,    45,     7,    95,    96,    97,   127,    99,   100,   131,
     132,   101,   102,    17,    18,   103,    19,     2,   106,    20,
       3
};

/* YYTABLE[YYPACT[STATE-NUM]] -- What to do in state STATE-NUM.  If
   positive, shift that token.  If negative, reduce the rule whose
   number is the opposite.  If YYTABLE_NINF, syntax error.  */
static const yytype_uint8 yytable[] =
{
      47,    24,    25,    26,    27,    28,    29,    30,    31,    32,
      33,    34,    35,    36,    37,    22,    23,   136,     1,    48,
      49,    50,    46,   138,   139,     4,     5,     8,     9,    10,
      11,    16,    38,    39,    21,    51,    52,    53,    54,    55,
      56,    57,    58,    59,    60,    61,    62,    63,    64,    65,
      66,    67,    68,    69,    70,    71,    72,    73,    74,    75,
      76,    77,    78,    79,    80,    81,    82,    83,    84,    85,
      86,    87,    88,    89,    90,    91,    92,    93,    94,   114,
     115,   142,   134,    43,   112,   117,   118,   119,   120,   121,
     122,    46,   123,   124,   125,   126,    98,   104,    48,    49,
      50,    22,    23,   107,   130,   149,   109,   113,   143,   137,
     146,   148,   115,   134,    51,    52,    53,    54,    55,    56,
      57,    58,    59,    60,    61,    62,    63,    64,    65,    66,
      67,    68,    69,    70,    71,    72,    73,    74,    75,    76,
      77,    78,    79,    80,    81,    82,    83,    84,    85,    86,
      87,    88,    89,    90,    91,    92,    93,    94,   128,   141,
     116,   150,   151,   153,   154,   111,   117,   118,   119,   120,
     121,   122,   147,   123,   124,   125,   126,    48,    49,    50,
      44,   129,   152,   133,   105,     0,   135,     0,     0,     0,
       0,     0,     0,    51,    52,    53,    54,    55,    56,    57,
      58,    59,    60,    61,    62,    63,    64,    65,    66,    67,
      68,    69,    70,    71,    72,    73,    74,    75,    76,    77,
      78,    79,    80,    81,    82,    83,    84,    85,    86,    87,
      88,    89,    90,    91,    92,    93,    94,   144,     0,   145,
       0,     0,     0,     0,     0,   117,   118,   119,   120,   121,
     122,     0,   123,   124,   125,   126,    48,    49,    50,     0,
       0,     0,     0,     0,     0,     0,     0,     0,     0,     0,
       0,     0,    51,    52,    53,    54,    55,    56,    57,    58,
      59,    60,    61,    62,    63,    64,    65,    66,    67,    68,
      69,    70,    71,    72,    73,    74,    75,    76,    77,    78,
      79,    80,    81,    82,    83,    84,    85,    86,    87,    88,
      89,    90,    91,    92,    93,    94,   110,     0,     0,     0,
       0,     0,     0,     0,     0,     0,     0,     0,     0,     0,
       0,     0,     0,     0,     0,     0,     0,     0,    24,    25,
      26,    27,    28,    29,    30,    31,    32,    33,    34,    35,
      36,    37,     0,     0,     0,     0,     0,     0,     0,     0,
       0,     0,     0,     0,     0,     0,     0,     0,     0,    38,
      39
};

static const yytype_int16 yycheck[] =
{
       6,    28,    29,    30,    31,    32,    33,    34,    35,    36,
      37,    38,    39,    40,    41,    24,    25,     7,     5,    25,
      26,    27,    12,     3,     4,    10,     5,     0,     6,    11,
       5,     5,    59,    60,     6,    41,    42,    43,    44,    45,
      46,    47,    48,    49,    50,    51,    52,    53,    54,    55,
      56,    57,    58,    59,    60,    61,    62,    63,    64,    65,
      66,    67,    68,    69,    70,    71,    72,    73,    74,    75,
      76,    77,    78,    79,    80,    81,    82,    83,    84,     6,
      97,   113,   102,     5,     7,    13,    14,    15,    16,    17,
      18,    12,    20,    21,    22,    23,     5,     5,    25,    26,
      27,    24,    25,     8,     5,   137,     9,     9,    12,     9,
       6,    10,   129,   133,    41,    42,    43,    44,    45,    46,
      47,    48,    49,    50,    51,    52,    53,    54,    55,    56,
      57,    58,    59,    60,    61,    62,    63,    64,    65,    66,
      67,    68,    69,    70,    71,    72,    73,    74,    75,    76,
      77,    78,    79,    80,    81,    82,    83,    84,     6,    11,
       7,     6,     6,     6,     6,    42,    13,    14,    15,    16,
      17,    18,   133,    20,    21,    22,    23,    25,    26,    27,
      15,    99,   145,   100,    20,    -1,   102,    -1,    -1,    -1,
      -1,    -1,    -1,    41,    42,    43,    44,    45,    46,    47,
      48,    49,    50,    51,    52,    53,    54,    55,    56,    57,
      58,    59,    60,    61,    62,    63,    64,    65,    66,    67,
      68,    69,    70,    71,    72,    73,    74,    75,    76,    77,
      78,    79,    80,    81,    82,    83,    84,     6,    -1,     7,
      -1,    -1,    -1,    -1,    -1,    13,    14,    15,    16,    17,
      18,    -1,    20,    21,    22,    23,    25,    26,    27,    -1,
      -1,    -1,    -1,    -1,    -1,    -1,    -1,    -1,    -1,    -1,
      -1,    -1,    41,    42,    43,    44,    45,    46,    47,    48,
      49,    50,    51,    52,    53,    54,    55,    56,    57,    58,
      59,    60,    61,    62,    63,    64,    65,    66,    67,    68,
      69,    70,    71,    72,    73,    74,    75,    76,    77,    78,
      79,    80,    81,    82,    83,    84,     6,    -1,    -1,    -1,
      -1,    -1,    -1,    -1,    -1,    -1,    -1,    -1,    -1,    -1,
      -1,    -1,    -1,    -1,    -1,    -1,    -1,    -1,    28,    29,
      30,    31,    32,    33,    34,    35,    36,    37,    38,    39,
      40,    41,    -1,    -1,    -1,    -1,    -1,    -1,    -1,    -1,
      -1,    -1,    -1,    -1,    -1,    -1,    -1,    -1,    -1,    59,
      60
};

/* YYSTOS[STATE-NUM] -- The symbol kind of the accessing symbol of
   state STATE-NUM.  */
static const yytype_int8 yystos[] =
{
       0,     5,   112,   115,    10,     5,    95,    97,     0,     6,
      11,     5,    88,    92,    93,    94,     5,   108,   109,   111,
     114,     6,    24,    25,    28,    29,    30,    31,    32,    33,
      34,    35,    36,    37,    38,    39,    40,    41,    59,    60,
      89,    90,    91,     5,    93,    96,    12,     6,    25,    26,
      27,    41,    42,    43,    44,    45,    46,    47,    48,    49,
      50,    51,    52,    53,    54,    55,    56,    57,    58,    59,
      60,    61,    62,    63,    64,    65,    66,    67,    68,    69,
      70,    71,    72,    73,    74,    75,    76,    77,    78,    79,
      80,    81,    82,    83,    84,    98,    99,   100,     5,   102,
     103,   106,   107,   110,     5,   111,   113,     8,    87,     9,
       6,    90,     7,     9,     6,    99,     7,    13,    14,    15,
      16,    17,    18,    20,    21,    22,    23,   101,     6,   100,
       5,   104,   105,   107,   106,   110,     7,     9,     3,     4,
      86,    11,    86,    12,     6,     7,     6,   105,    10,    86,
       6,     6,   101,     6,     6
};

/* YYR1[RULE-NUM] -- Symbol kind of the left-hand side of rule RULE-NUM.  */
static const yytype_int8 yyr1[] =
{
       0,    85,    86,    86,    87,    88,    89,    89,    89,    89,
      89,    89,    89,    89,    89,    89,    89,    89,    89,    89,
      89,    89,    90,    91,    91,    92,    93,    93,    94,    94,
      95,    96,    97,    98,    98,    98,    98,    98,    98,    98,
      98,    98,    98,    98,    98,    98,    98,    98,    98,    98,
      98,    98,    98,    98,    98,    98,    98,    98,    98,    98,
      98,    98,    98,    98,    98,    98,    98,    98,    98,    98,
      98,    98,    98,    98,    98,    98,    98,    98,    98,    98,
      99,   100,   100,   101,   101,   101,   101,   101,   101,   101,
     101,   101,   101,   102,   103,   103,   104,   105,   106,   106,
     107,   107,   108,   109,   109,   110,   111,   111,   112,   113,
     114,   114,   115
};

/* YYR2[RULE-NUM] -- Number of symbols on the right-hand side of rule RULE-NUM.  */
static const yytype_int8 yyr2[] =
{
       0,     2,     1,     1,     1,     2,     1,     1,     1,     1,
       1,     1,     1,     1,     1,     1,     1,     1,     1,     1,
       1,     1,     3,     1,     2,     3,     6,     1,     1,     2,
       3,     4,     3,     1,     1,     1,     1,     1,     1,     1,
       1,     1,     1,     1,     1,     1,     1,     1,     1,     1,
       1,     1,     1,     1,     1,     1,     1,     1,     1,     1,
       1,     1,     1,     1,     1,     1,     1,     1,     1,     1,
       1,     1,     1,     1,     1,     1,     1,     1,     1,     1,
       3,     1,     2,     1,     1,     1,     1,     1,     1,     1,
       1,     1,     1,     2,     3,     2,     3,     2,     3,     2,
       1,     2,     2,     3,     2,     4,     3,     2,     3,     4,
       1,     2,     4
};


enum { YYENOMEM = -2 };

#define yyerrok         (yyerrstatus = 0)
#define yyclearin       (yychar = TCMLEMPTY)

#define YYACCEPT        goto yyacceptlab
#define YYABORT         goto yyabortlab
#define YYERROR         goto yyerrorlab
#define YYNOMEM         goto yyexhaustedlab


#define YYRECOVERING()  (!!yyerrstatus)

#define YYBACKUP(Token, Value)                                    \
  do                                                              \
    if (yychar == TCMLEMPTY)                                        \
      {                                                           \
        yychar = (Token);                                         \
        yylval = (Value);                                         \
        YYPOPSTACK (yylen);                                       \
        yystate = *yyssp;                                         \
        goto yybackup;                                            \
      }                                                           \
    else                                                          \
      {                                                           \
        yyerror (YY_("syntax error: cannot back up")); \
        YYERROR;                                                  \
      }                                                           \
  while (0)

/* Backward compatibility with an undocumented macro.
   Use TCMLerror or TCMLUNDEF. */
#define YYERRCODE TCMLUNDEF


/* Enable debugging if requested.  */
#if TCMLDEBUG

# ifndef YYFPRINTF
#  include <stdio.h> /* INFRINGES ON USER NAME SPACE */
#  define YYFPRINTF fprintf
# endif

# define YYDPRINTF(Args)                        \
do {                                            \
  if (yydebug)                                  \
    YYFPRINTF Args;                             \
} while (0)




# define YY_SYMBOL_PRINT(Title, Kind, Value, Location)                    \
do {                                                                      \
  if (yydebug)                                                            \
    {                                                                     \
      YYFPRINTF (stderr, "%s ", Title);                                   \
      yy_symbol_print (stderr,                                            \
                  Kind, Value); \
      YYFPRINTF (stderr, "\n");                                           \
    }                                                                     \
} while (0)


/*-----------------------------------.
| Print this symbol's value on YYO.  |
`-----------------------------------*/

static void
yy_symbol_value_print (FILE *yyo,
                       yysymbol_kind_t yykind, YYSTYPE const * const yyvaluep)
{
  FILE *yyoutput = yyo;
  YY_USE (yyoutput);
  if (!yyvaluep)
    return;
  YY_IGNORE_MAYBE_UNINITIALIZED_BEGIN
  YY_USE (yykind);
  YY_IGNORE_MAYBE_UNINITIALIZED_END
}


/*---------------------------.
| Print this symbol on YYO.  |
`---------------------------*/

static void
yy_symbol_print (FILE *yyo,
                 yysymbol_kind_t yykind, YYSTYPE const * const yyvaluep)
{
  YYFPRINTF (yyo, "%s %s (",
             yykind < YYNTOKENS ? "token" : "nterm", yysymbol_name (yykind));

  yy_symbol_value_print (yyo, yykind, yyvaluep);
  YYFPRINTF (yyo, ")");
}

/*------------------------------------------------------------------.
| yy_stack_print -- Print the state stack from its BOTTOM up to its |
| TOP (included).                                                   |
`------------------------------------------------------------------*/

static void
yy_stack_print (yy_state_t *yybottom, yy_state_t *yytop)
{
  YYFPRINTF (stderr, "Stack now");
  for (; yybottom <= yytop; yybottom++)
    {
      int yybot = *yybottom;
      YYFPRINTF (stderr, " %d", yybot);
    }
  YYFPRINTF (stderr, "\n");
}

# define YY_STACK_PRINT(Bottom, Top)                            \
do {                                                            \
  if (yydebug)                                                  \
    yy_stack_print ((Bottom), (Top));                           \
} while (0)


/*------------------------------------------------.
| Report that the YYRULE is going to be reduced.  |
`------------------------------------------------*/

static void
yy_reduce_print (yy_state_t *yyssp, YYSTYPE *yyvsp,
                 int yyrule)
{
  int yylno = yyrline[yyrule];
  int yynrhs = yyr2[yyrule];
  int yyi;
  YYFPRINTF (stderr, "Reducing stack by rule %d (line %d):\n",
             yyrule - 1, yylno);
  /* The symbols being reduced.  */
  for (yyi = 0; yyi < yynrhs; yyi++)
    {
      YYFPRINTF (stderr, "   $%d = ", yyi + 1);
      yy_symbol_print (stderr,
                       YY_ACCESSING_SYMBOL (+yyssp[yyi + 1 - yynrhs]),
                       &yyvsp[(yyi + 1) - (yynrhs)]);
      YYFPRINTF (stderr, "\n");
    }
}

# define YY_REDUCE_PRINT(Rule)          \
do {                                    \
  if (yydebug)                          \
    yy_reduce_print (yyssp, yyvsp, Rule); \
} while (0)

/* Nonzero means print parse trace.  It is left uninitialized so that
   multiple parsers can coexist.  */
int yydebug;
#else /* !TCMLDEBUG */
# define YYDPRINTF(Args) ((void) 0)
# define YY_SYMBOL_PRINT(Title, Kind, Value, Location)
# define YY_STACK_PRINT(Bottom, Top)
# define YY_REDUCE_PRINT(Rule)
#endif /* !TCMLDEBUG */


/* YYINITDEPTH -- initial size of the parser's stacks.  */
#ifndef YYINITDEPTH
# define YYINITDEPTH 200
#endif

/* YYMAXDEPTH -- maximum size the stacks can grow to (effective only
   if the built-in stack extension method is used).

   Do not make this value too large; the results are undefined if
   YYSTACK_ALLOC_MAXIMUM < YYSTACK_BYTES (YYMAXDEPTH)
   evaluated with infinite-precision integer arithmetic.  */

#ifndef YYMAXDEPTH
# define YYMAXDEPTH 10000
#endif






/*-----------------------------------------------.
| Release the memory associated to this symbol.  |
`-----------------------------------------------*/

static void
yydestruct (const char *yymsg,
            yysymbol_kind_t yykind, YYSTYPE *yyvaluep)
{
  YY_USE (yyvaluep);
  if (!yymsg)
    yymsg = "Deleting";
  YY_SYMBOL_PRINT (yymsg, yykind, yyvaluep, yylocationp);

  YY_IGNORE_MAYBE_UNINITIALIZED_BEGIN
  YY_USE (yykind);
  YY_IGNORE_MAYBE_UNINITIALIZED_END
}


/* Lookahead token kind.  */
int yychar;

/* The semantic value of the lookahead symbol.  */
YYSTYPE yylval;
/* Number of syntax errors so far.  */
int yynerrs;




/*----------.
| yyparse.  |
`----------*/

int
yyparse (void)
{
    yy_state_fast_t yystate = 0;
    /* Number of tokens to shift before error messages enabled.  */
    int yyerrstatus = 0;

    /* Refer to the stacks through separate pointers, to allow yyoverflow
       to reallocate them elsewhere.  */

    /* Their size.  */
    YYPTRDIFF_T yystacksize = YYINITDEPTH;

    /* The state stack: array, bottom, top.  */
    yy_state_t yyssa[YYINITDEPTH];
    yy_state_t *yyss = yyssa;
    yy_state_t *yyssp = yyss;

    /* The semantic value stack: array, bottom, top.  */
    YYSTYPE yyvsa[YYINITDEPTH];
    YYSTYPE *yyvs = yyvsa;
    YYSTYPE *yyvsp = yyvs;

  int yyn;
  /* The return value of yyparse.  */
  int yyresult;
  /* Lookahead symbol kind.  */
  yysymbol_kind_t yytoken = YYSYMBOL_YYEMPTY;
  /* The variables used to return semantic value and location from the
     action routines.  */
  YYSTYPE yyval;



#define YYPOPSTACK(N)   (yyvsp -= (N), yyssp -= (N))

  /* The number of symbols on the RHS of the reduced rule.
     Keep to zero when no symbol should be popped.  */
  int yylen = 0;

  YYDPRINTF ((stderr, "Starting parse\n"));

  yychar = TCMLEMPTY; /* Cause a token to be read.  */

  goto yysetstate;


/*------------------------------------------------------------.
| yynewstate -- push a new state, which is found in yystate.  |
`------------------------------------------------------------*/
yynewstate:
  /* In all cases, when you get here, the value and location stacks
     have just been pushed.  So pushing a state here evens the stacks.  */
  yyssp++;


/*--------------------------------------------------------------------.
| yysetstate -- set current state (the top of the stack) to yystate.  |
`--------------------------------------------------------------------*/
yysetstate:
  YYDPRINTF ((stderr, "Entering state %d\n", yystate));
  YY_ASSERT (0 <= yystate && yystate < YYNSTATES);
  YY_IGNORE_USELESS_CAST_BEGIN
  *yyssp = YY_CAST (yy_state_t, yystate);
  YY_IGNORE_USELESS_CAST_END
  YY_STACK_PRINT (yyss, yyssp);

  if (yyss + yystacksize - 1 <= yyssp)
#if !defined yyoverflow && !defined YYSTACK_RELOCATE
    YYNOMEM;
#else
    {
      /* Get the current used size of the three stacks, in elements.  */
      YYPTRDIFF_T yysize = yyssp - yyss + 1;

# if defined yyoverflow
      {
        /* Give user a chance to reallocate the stack.  Use copies of
           these so that the &'s don't force the real ones into
           memory.  */
        yy_state_t *yyss1 = yyss;
        YYSTYPE *yyvs1 = yyvs;

        /* Each stack pointer address is followed by the size of the
           data in use in that stack, in bytes.  This used to be a
           conditional around just the two extra args, but that might
           be undefined if yyoverflow is a macro.  */
        yyoverflow (YY_("memory exhausted"),
                    &yyss1, yysize * YYSIZEOF (*yyssp),
                    &yyvs1, yysize * YYSIZEOF (*yyvsp),
                    &yystacksize);
        yyss = yyss1;
        yyvs = yyvs1;
      }
# else /* defined YYSTACK_RELOCATE */
      /* Extend the stack our own way.  */
      if (YYMAXDEPTH <= yystacksize)
        YYNOMEM;
      yystacksize *= 2;
      if (YYMAXDEPTH < yystacksize)
        yystacksize = YYMAXDEPTH;

      {
        yy_state_t *yyss1 = yyss;
        union yyalloc *yyptr =
          YY_CAST (union yyalloc *,
                   YYSTACK_ALLOC (YY_CAST (YYSIZE_T, YYSTACK_BYTES (yystacksize))));
        if (! yyptr)
          YYNOMEM;
        YYSTACK_RELOCATE (yyss_alloc, yyss);
        YYSTACK_RELOCATE (yyvs_alloc, yyvs);
#  undef YYSTACK_RELOCATE
        if (yyss1 != yyssa)
          YYSTACK_FREE (yyss1);
      }
# endif

      yyssp = yyss + yysize - 1;
      yyvsp = yyvs + yysize - 1;

      YY_IGNORE_USELESS_CAST_BEGIN
      YYDPRINTF ((stderr, "Stack size increased to %ld\n",
                  YY_CAST (long, yystacksize)));
      YY_IGNORE_USELESS_CAST_END

      if (yyss + yystacksize - 1 <= yyssp)
        YYABORT;
    }
#endif /* !defined yyoverflow && !defined YYSTACK_RELOCATE */


  if (yystate == YYFINAL)
    YYACCEPT;

  goto yybackup;


/*-----------.
| yybackup.  |
`-----------*/
yybackup:
  /* Do appropriate processing given the current state.  Read a
     lookahead token if we need one and don't already have one.  */

  /* First try to decide what to do without reference to lookahead token.  */
  yyn = yypact[yystate];
  if (yypact_value_is_default (yyn))
    goto yydefault;

  /* Not known => get a lookahead token if don't already have one.  */

  /* YYCHAR is either empty, or end-of-input, or a valid lookahead.  */
  if (yychar == TCMLEMPTY)
    {
      YYDPRINTF ((stderr, "Reading a token\n"));
      yychar = yylex ();
    }

  if (yychar <= TCMLEOF)
    {
      yychar = TCMLEOF;
      yytoken = YYSYMBOL_YYEOF;
      YYDPRINTF ((stderr, "Now at end of input.\n"));
    }
  else if (yychar == TCMLerror)
    {
      /* The scanner already issued an error message, process directly
         to error recovery.  But do not keep the error token as
         lookahead, it is too special and may lead us to an endless
         loop in error recovery. */
      yychar = TCMLUNDEF;
      yytoken = YYSYMBOL_YYerror;
      goto yyerrlab1;
    }
  else
    {
      yytoken = YYTRANSLATE (yychar);
      YY_SYMBOL_PRINT ("Next token is", yytoken, &yylval, &yylloc);
    }

  /* If the proper action on seeing token YYTOKEN is to reduce or to
     detect an error, take that action.  */
  yyn += yytoken;
  if (yyn < 0 || YYLAST < yyn || yycheck[yyn] != yytoken)
    goto yydefault;
  yyn = yytable[yyn];
  if (yyn <= 0)
    {
      if (yytable_value_is_error (yyn))
        goto yyerrlab;
      yyn = -yyn;
      goto yyreduce;
    }

  /* Count tokens shifted since error; after three, turn off error
     status.  */
  if (yyerrstatus)
    yyerrstatus--;

  /* Shift the lookahead token.  */
  YY_SYMBOL_PRINT ("Shifting", yytoken, &yylval, &yylloc);
  yystate = yyn;
  YY_IGNORE_MAYBE_UNINITIALIZED_BEGIN
  *++yyvsp = yylval;
  YY_IGNORE_MAYBE_UNINITIALIZED_END

  /* Discard the shifted token.  */
  yychar = TCMLEMPTY;
  goto yynewstate;


/*-----------------------------------------------------------.
| yydefault -- do the default action for the current state.  |
`-----------------------------------------------------------*/
yydefault:
  yyn = yydefact[yystate];
  if (yyn == 0)
    goto yyerrlab;
  goto yyreduce;


/*-----------------------------.
| yyreduce -- do a reduction.  |
`-----------------------------*/
yyreduce:
  /* yyn is the number of a rule to reduce with.  */
  yylen = yyr2[yyn];

  /* If YYLEN is nonzero, implement the default value of the action:
     '$$ = $1'.

     Otherwise, the following line sets YYVAL to garbage.
     This behavior is undocumented and Bison
     users should not rely upon it.  Assigning to YYVAL
     unconditionally makes the parser a bit smaller, and it avoids a
     GCC warning that YYVAL may be used uninitialized.  */
  yyval = yyvsp[1-yylen];


  YY_REDUCE_PRINT (yyn);
  switch (yyn)
    {
  case 2: /* value: STRING  */
#line 65 "TCML.y"
                                        {
						TCML_TRACE("value			->STRING\n");
					}
#line 1395 "TCML.cpp"
    break;

  case 3: /* value: INT_NUM  */
#line 69 "TCML.y"
                                        {
						TCML_TRACE("value			->INT_NUM\n");
					}
#line 1403 "TCML.cpp"
    break;

  case 4: /* identifier: IDENTIFIER  */
#line 74 "TCML.y"
                                        {
						TCML_TRACE("identifier		->IDENTIFIER\n");
						strcpy_s(tcml_identifier, TCMLlval.string_value);
					
						TCML_TRACE(":identifier %s\n", tcml_identifier);
					}
#line 1414 "TCML.cpp"
    break;

  case 5: /* font_def_start: BRACKET_OPEN FONT  */
#line 83 "TCML.y"
                                        {
						add_tcml_logfont();
					}
#line 1422 "TCML.cpp"
    break;

  case 6: /* font_attr: ID  */
#line 88 "TCML.y"
                                        {
						tcml_attr = ID;	
					}
#line 1430 "TCML.cpp"
    break;

  case 7: /* font_attr: HEIGHT  */
#line 92 "TCML.y"
                                        {
						tcml_attr = HEIGHT;	
					}
#line 1438 "TCML.cpp"
    break;

  case 8: /* font_attr: WIDTH  */
#line 96 "TCML.y"
                                        {
						tcml_attr = WIDTH;	
					}
#line 1446 "TCML.cpp"
    break;

  case 9: /* font_attr: FACENAME  */
#line 100 "TCML.y"
                                        {
						tcml_attr = FACENAME;	
					}
#line 1454 "TCML.cpp"
    break;

  case 10: /* font_attr: ESCAPEMENT  */
#line 104 "TCML.y"
                                        {
						tcml_attr = ESCAPEMENT;	
					}
#line 1462 "TCML.cpp"
    break;

  case 11: /* font_attr: ORIENTATION  */
#line 108 "TCML.y"
                                        {
						tcml_attr = ORIENTATION;	
					}
#line 1470 "TCML.cpp"
    break;

  case 12: /* font_attr: WEIGHT  */
#line 112 "TCML.y"
                                        {
						tcml_attr = WEIGHT;	
					}
#line 1478 "TCML.cpp"
    break;

  case 13: /* font_attr: ITALIC  */
#line 116 "TCML.y"
                                        {
						tcml_attr = ITALIC;	
					}
#line 1486 "TCML.cpp"
    break;

  case 14: /* font_attr: UNDERLINE  */
#line 120 "TCML.y"
                                        {
						tcml_attr = UNDERLINE;	
					}
#line 1494 "TCML.cpp"
    break;

  case 15: /* font_attr: STRIKEOUT  */
#line 124 "TCML.y"
                                        {
						tcml_attr = STRIKEOUT;	
					}
#line 1502 "TCML.cpp"
    break;

  case 16: /* font_attr: CHARSET  */
#line 128 "TCML.y"
                                        {
						tcml_attr = CHARSET;	
					}
#line 1510 "TCML.cpp"
    break;

  case 17: /* font_attr: OUTPRECISION  */
#line 132 "TCML.y"
                                        {
						tcml_attr = OUTPRECISION;	
					}
#line 1518 "TCML.cpp"
    break;

  case 18: /* font_attr: CLIPPRECISION  */
#line 136 "TCML.y"
                                        {
						tcml_attr = CLIPPRECISION;	
					}
#line 1526 "TCML.cpp"
    break;

  case 19: /* font_attr: QUALITY  */
#line 140 "TCML.y"
                                        {
						tcml_attr = QUALITY;	
					}
#line 1534 "TCML.cpp"
    break;

  case 20: /* font_attr: PITCHANDFAMILY  */
#line 144 "TCML.y"
                                        {
						tcml_attr = PITCHANDFAMILY;	
					}
#line 1542 "TCML.cpp"
    break;

  case 21: /* font_attr: FACECLR  */
#line 148 "TCML.y"
                                        {
						tcml_attr = FACECLR;
					}
#line 1550 "TCML.cpp"
    break;

  case 22: /* set_font_attr: font_attr SET value  */
#line 153 "TCML.y"
                                        {
						if(0!=set_font_attr(tcml_attr))
						{
							return -5;
						}
					}
#line 1561 "TCML.cpp"
    break;

  case 23: /* set_font_attr_list: set_font_attr  */
#line 161 "TCML.y"
                                        {
					}
#line 1568 "TCML.cpp"
    break;

  case 24: /* set_font_attr_list: set_font_attr_list set_font_attr  */
#line 164 "TCML.y"
                                        {
					}
#line 1575 "TCML.cpp"
    break;

  case 25: /* font_def: font_def_start set_font_attr_list BRACKET_CLOSE  */
#line 168 "TCML.y"
                                        {
						
					}
#line 1583 "TCML.cpp"
    break;

  case 26: /* definition: BRACKET_OPEN DEFINE identifier SET value BRACKET_CLOSE  */
#line 173 "TCML.y"
                                        {
						TCML_TRACE("definition		->BRACKET_OPEN DEFINE IDENTIFIER SET value BRACKET_CLOSE\n");
						define(tcml_identifier, TCMLlval.integer_value);
					}
#line 1592 "TCML.cpp"
    break;

  case 27: /* definition: font_def  */
#line 178 "TCML.y"
                                        {

					}
#line 1600 "TCML.cpp"
    break;

  case 28: /* definition_list: definition  */
#line 183 "TCML.y"
                                        {
						TCML_TRACE("definition_list		->definition\n");
					}
#line 1608 "TCML.cpp"
    break;

  case 29: /* definition_list: definition_list definition  */
#line 187 "TCML.y"
                                        {
						TCML_TRACE("defintion_list		->definition_list definition\n");
					}
#line 1616 "TCML.cpp"
    break;

  case 30: /* start_header: BRACKET_OPEN HEAD BRACKET_CLOSE  */
#line 192 "TCML.y"
                                        {
						TCML_TRACE("start_header		->BRACKET_OPEN HEAD BRACKET_CLOSE\n");
					}
#line 1624 "TCML.cpp"
    break;

  case 31: /* end_header: BRACKET_OPEN SLASH HEAD BRACKET_CLOSE  */
#line 197 "TCML.y"
                                        {
						TCML_TRACE("end_header		->BRACKET_OPEN SLASH HEAD BRACKET_CLOSE\n");
					}
#line 1632 "TCML.cpp"
    break;

  case 32: /* header: start_header definition_list end_header  */
#line 202 "TCML.y"
                                        {
						TCML_TRACE("header			->start_header definition_list end_header\n");
					}
#line 1640 "TCML.cpp"
    break;

  case 33: /* attr: ID  */
#line 207 "TCML.y"
                                        {
						TCML_TRACE("attr			->ID\n");
						tcml_attr = ID;
					}
#line 1649 "TCML.cpp"
    break;

  case 34: /* attr: LCLICK  */
#line 212 "TCML.y"
                                        {
						tcml_attr = LCLICK;
					}
#line 1657 "TCML.cpp"
    break;

  case 35: /* attr: RCLICK  */
#line 216 "TCML.y"
                                        {
						tcml_attr = RCLICK;
					}
#line 1665 "TCML.cpp"
    break;

  case 36: /* attr: DBLCLICK  */
#line 220 "TCML.y"
                                        {
						tcml_attr = DBLCLICK;
					}
#line 1673 "TCML.cpp"
    break;

  case 37: /* attr: LINEUP  */
#line 224 "TCML.y"
                                        {
						tcml_attr = LINEUP;
					}
#line 1681 "TCML.cpp"
    break;

  case 38: /* attr: LINEDOWN  */
#line 228 "TCML.y"
                                        {
						tcml_attr = LINEDOWN;
					}
#line 1689 "TCML.cpp"
    break;

  case 39: /* attr: VSCROLL  */
#line 232 "TCML.y"
                                        {
						tcml_attr = VSCROLL;
					}
#line 1697 "TCML.cpp"
    break;

  case 40: /* attr: HSCROLL  */
#line 236 "TCML.y"
                                        {
						tcml_attr = HSCROLL;
					}
#line 1705 "TCML.cpp"
    break;

  case 41: /* attr: SELCHANGE  */
#line 240 "TCML.y"
                                        {
						tcml_attr = SELCHANGE;
					}
#line 1713 "TCML.cpp"
    break;

  case 42: /* attr: TABACTIVE  */
#line 244 "TCML.y"
                                        {
						tcml_attr = TABACTIVE;
					}
#line 1721 "TCML.cpp"
    break;

  case 43: /* attr: ENTER  */
#line 248 "TCML.y"
                                        {
						tcml_attr = ENTER;
					}
#line 1729 "TCML.cpp"
    break;

  case 44: /* attr: ESC  */
#line 252 "TCML.y"
                                        {
						tcml_attr = ESC;
					}
#line 1737 "TCML.cpp"
    break;

  case 45: /* attr: TEXT_DEF  */
#line 256 "TCML.y"
                                        {
						TCML_TRACE("attr			->TEXT_DEF\n");
						tcml_attr = TEXT_DEF;
					}
#line 1746 "TCML.cpp"
    break;

  case 46: /* attr: SOUND  */
#line 261 "TCML.y"
                                        {
						TCML_TRACE("attr			->SOUND\n");
						tcml_attr = SOUND;
					}
#line 1755 "TCML.cpp"
    break;

  case 47: /* attr: HMARGINE  */
#line 266 "TCML.y"
                                        {
						TCML_TRACE("attr			->HMARGINE\n");
						tcml_attr = HMARGINE;
					}
#line 1764 "TCML.cpp"
    break;

  case 48: /* attr: VMARGINE  */
#line 271 "TCML.y"
                                        {
						TCML_TRACE("attr			->VMARGINE\n");
						tcml_attr = VMARGINE;
					}
#line 1773 "TCML.cpp"
    break;

  case 49: /* attr: POSX  */
#line 276 "TCML.y"
                                        {
						TCML_TRACE("attr			->POSX\n");
						tcml_attr = POSX;
					}
#line 1782 "TCML.cpp"
    break;

  case 50: /* attr: POSY  */
#line 281 "TCML.y"
                                        {
						TCML_TRACE("attr			->POSY\n");
						tcml_attr = POSY;
					}
#line 1791 "TCML.cpp"
    break;

  case 51: /* attr: WIDTH  */
#line 286 "TCML.y"
                                        {
						TCML_TRACE("attr			->WIDTH\n");
						tcml_attr = WIDTH;
					}
#line 1800 "TCML.cpp"
    break;

  case 52: /* attr: HEIGHT  */
#line 291 "TCML.y"
                                        {
						TCML_TRACE("attr			->HEIGHT\n");
						tcml_attr = HEIGHT;
					}
#line 1809 "TCML.cpp"
    break;

  case 53: /* attr: DEFAULT  */
#line 296 "TCML.y"
                                        {
						TCML_TRACE("attr			->DEFAULT\n");
						tcml_attr = DEFAULT;
					}
#line 1818 "TCML.cpp"
    break;

  case 54: /* attr: DISABLE  */
#line 301 "TCML.y"
                                        {
						TCML_TRACE("attr			->DISABLE\n");
						tcml_attr = DISABLE;
					}
#line 1827 "TCML.cpp"
    break;

  case 55: /* attr: ENABLE  */
#line 306 "TCML.y"
                                        {
						TCML_TRACE("attr			->ENABLE\n");
						tcml_attr = ENABLE;
					}
#line 1836 "TCML.cpp"
    break;

  case 56: /* attr: ALIGN  */
#line 311 "TCML.y"
                                        {
						TCML_TRACE("attr			->ALIGN\n");
						tcml_attr = ALIGN;
					}
#line 1845 "TCML.cpp"
    break;

  case 57: /* attr: BLT  */
#line 316 "TCML.y"
                                        {
						TCML_TRACE("attr			->BLT\n");
						tcml_attr = BLT;
					}
#line 1854 "TCML.cpp"
    break;

  case 58: /* attr: DOWN  */
#line 321 "TCML.y"
                                        {
						TCML_TRACE("attr			->DOWN\n");
						tcml_attr = DOWN;
					}
#line 1863 "TCML.cpp"
    break;

  case 59: /* attr: UP  */
#line 326 "TCML.y"
                                        {
						TCML_TRACE("attr			->UP\n");
						tcml_attr = UP;
					}
#line 1872 "TCML.cpp"
    break;

  case 60: /* attr: HOVER  */
#line 331 "TCML.y"
                                        {
						TCML_TRACE("attr			->HOVER\n");
						tcml_attr = HOVER;
					}
#line 1881 "TCML.cpp"
    break;

  case 61: /* attr: UPLEFT  */
#line 336 "TCML.y"
                                        {
						TCML_TRACE("attr			->UPLEFT\n");
						tcml_attr = UPLEFT;
					}
#line 1890 "TCML.cpp"
    break;

  case 62: /* attr: DOWNRIGHT  */
#line 341 "TCML.y"
                                        {
						TCML_TRACE("attr			->DOWNRIGHT\n");
						tcml_attr = DOWNRIGHT;
					}
#line 1899 "TCML.cpp"
    break;

  case 63: /* attr: BAR  */
#line 346 "TCML.y"
                                        {
						TCML_TRACE("attr			->BAR\n");
						tcml_attr = BAR;
					}
#line 1908 "TCML.cpp"
    break;

  case 64: /* attr: CARET  */
#line 351 "TCML.y"
                                        {
						TCML_TRACE("attr			->CARET\n");
						tcml_attr = CARET;
					}
#line 1917 "TCML.cpp"
    break;

  case 65: /* attr: ITEM  */
#line 356 "TCML.y"
                                        {
						TCML_TRACE("attr			->ITEM\n");
						tcml_attr = ITEM;
					}
#line 1926 "TCML.cpp"
    break;

  case 66: /* attr: VERTICAL  */
#line 361 "TCML.y"
                                        {
						TCML_TRACE("attr			->VERTICAL\n");
						tcml_attr = VERTICAL;
					}
#line 1935 "TCML.cpp"
    break;

  case 67: /* attr: DROP  */
#line 367 "TCML.y"
                                        {
						TCML_TRACE("attr			->DROP\n");
						tcml_attr = DROP;
					}
#line 1944 "TCML.cpp"
    break;

  case 68: /* attr: DOWNLIST  */
#line 372 "TCML.y"
                                        {
						TCML_TRACE("attr			->DOWNLIST\n");
						tcml_attr = DOWNLIST;
					}
#line 1953 "TCML.cpp"
    break;

  case 69: /* attr: BTNTAB  */
#line 377 "TCML.y"
                                        {
						TCML_TRACE("attr			->BTNTAB\n");
						tcml_attr = BTNTAB;
					}
#line 1962 "TCML.cpp"
    break;

  case 70: /* attr: FONT  */
#line 382 "TCML.y"
                                        {
						TCML_TRACE("attr			->FONT\n");
						tcml_attr = FONT;
					}
#line 1971 "TCML.cpp"
    break;

  case 71: /* attr: TIPFONT  */
#line 387 "TCML.y"
                                        {
						TCML_TRACE("attr			->TIPFONT\n");
						tcml_attr = TIPFONT;
					}
#line 1980 "TCML.cpp"
    break;

  case 72: /* attr: COLOR  */
#line 392 "TCML.y"
                                        {
						TCML_TRACE("attr			->COLOR\n");
						tcml_attr = COLOR;
					}
#line 1989 "TCML.cpp"
    break;

  case 73: /* attr: SUPER  */
#line 397 "TCML.y"
                                        {
						TCML_TRACE("attr			->SUPER\n");
						tcml_attr = SUPER;
					}
#line 1998 "TCML.cpp"
    break;

  case 74: /* attr: SUB  */
#line 402 "TCML.y"
                                        {
						TCML_TRACE("attr			->SUB\n");
						tcml_attr = SUB;
					}
#line 2007 "TCML.cpp"
    break;

  case 75: /* attr: SUPERLEVEL  */
#line 407 "TCML.y"
                                        {
						TCML_TRACE("attr			->SUPERLEVEL\n");
						tcml_attr = SUPERLEVEL;
					}
#line 2016 "TCML.cpp"
    break;

  case 76: /* attr: TOOLTIP  */
#line 412 "TCML.y"
                                        {
						TCML_TRACE("attr			->TOOLTIP\n");
						tcml_attr = TOOLTIP;
					}
#line 2025 "TCML.cpp"
    break;

  case 77: /* attr: PASSWORD  */
#line 417 "TCML.y"
                                        {
						TCML_TRACE("attr			->PASSWORD\n");
						tcml_attr = PASSWORD;
					}
#line 2034 "TCML.cpp"
    break;

  case 78: /* attr: STATEBUTTON  */
#line 422 "TCML.y"
                                        {
						TCML_TRACE("attr			->STATEBUTTON\n");
						tcml_attr = STATEBUTTON;
					}
#line 2043 "TCML.cpp"
    break;

  case 79: /* attr: TEST  */
#line 427 "TCML.y"
                                        {
						TCML_TRACE("attr			->TEST\n");
						tcml_attr = TEST;
					}
#line 2052 "TCML.cpp"
    break;

  case 80: /* set_attr: attr SET value  */
#line 433 "TCML.y"
                                        {
						TCML_TRACE("set_attr		->attr SET value\n");
						{
							int ret;
							ret = set_attr(tcml_attr);
							switch(ret)
							{
							case -1:TCML_TRACE("Unknown attribute name\n");break;
							case -2:TCML_TRACE("Unknown attribute value\n");break;
							}

							if(0!=ret)
								return ret;
						}
					}
#line 2072 "TCML.cpp"
    break;

  case 81: /* set_attr_list: set_attr  */
#line 450 "TCML.y"
                                        {
						TCML_TRACE("set_attr_list		->set_attr\n");
					}
#line 2080 "TCML.cpp"
    break;

  case 82: /* set_attr_list: set_attr_list set_attr  */
#line 454 "TCML.y"
                                        {
						TCML_TRACE("set_attr_list		->set_attr_list set_attr\n");
					}
#line 2088 "TCML.cpp"
    break;

  case 83: /* component_type: COMPONENT  */
#line 459 "TCML.y"
                                        {
						TCML_TRACE("component_type		->COMPONENT\n");
						tcml_type = TCML_TYPE_COMPONENT;
					}
#line 2097 "TCML.cpp"
    break;

  case 84: /* component_type: BUTTON  */
#line 464 "TCML.y"
                                        {
						TCML_TRACE("component_type		->BUTTON\n");
						tcml_type = TCML_TYPE_BUTTON;
					}
#line 2106 "TCML.cpp"
    break;

  case 85: /* component_type: SCROLL  */
#line 469 "TCML.y"
                                        {
						TCML_TRACE("component_type		->SCROLL\n");
						tcml_type = TCML_TYPE_SCROLL;
					}
#line 2115 "TCML.cpp"
    break;

  case 86: /* component_type: EDIT  */
#line 474 "TCML.y"
                                        {
						TCML_TRACE("component_type		->EDIT\n");
						tcml_type = TCML_TYPE_EDIT;
					}
#line 2124 "TCML.cpp"
    break;

  case 87: /* component_type: LIST  */
#line 479 "TCML.y"
                                        {
						TCML_TRACE("component_type		->LIST\n");
						tcml_type = TCML_TYPE_LIST;
					}
#line 2133 "TCML.cpp"
    break;

  case 88: /* component_type: COMBO  */
#line 484 "TCML.y"
                                        {
						TCML_TRACE("component_type		->COMBO\n");
						tcml_type = TCML_TYPE_COMBO;
					}
#line 2142 "TCML.cpp"
    break;

  case 89: /* component_type: TABCTRL  */
#line 489 "TCML.y"
                                        {
						TCML_TRACE("component_type		->TABCTRL\n");
						tcml_type = TCML_TYPE_TABCTRL;
					}
#line 2151 "TCML.cpp"
    break;

  case 90: /* component_type: GAUGE  */
#line 494 "TCML.y"
                                        {
						TCML_TRACE("component_type		->GAUGE\n");
						tcml_type = TCML_TYPE_GAUGE;
					}
#line 2160 "TCML.cpp"
    break;

  case 91: /* component_type: METER  */
#line 499 "TCML.y"
                                        {
						TCML_TRACE("component_type		->METER\n");
						tcml_type = TCML_TYPE_METER;
					}
#line 2169 "TCML.cpp"
    break;

  case 92: /* component_type: IMAGELIST  */
#line 504 "TCML.y"
                                        {
						TCML_TRACE("component_type		->IMAGELIST\n");
						tcml_type = TCML_TYPE_IMAGELIST;
					}
#line 2178 "TCML.cpp"
    break;

  case 93: /* start_component_sign: BRACKET_OPEN component_type  */
#line 510 "TCML.y"
                                        {
						TCML_TRACE("start_component_sign	->BRACKET_OPEN component_type\n");
						if(0!=add_component(tcml_type))
						{
							TCML_TRACE("compile error 002\n");
							return -1;
						}
					}
#line 2191 "TCML.cpp"
    break;

  case 94: /* start_component: start_component_sign set_attr_list BRACKET_CLOSE  */
#line 520 "TCML.y"
                                        {
						TCML_TRACE("start_component		->start_component_sign set_attr_list BRACKET_CLOSE\n");
					}
#line 2199 "TCML.cpp"
    break;

  case 95: /* start_component: start_component_sign BRACKET_CLOSE  */
#line 524 "TCML.y"
                                        {
						TCML_TRACE("start_component		->start_component_sign BRACKET_CLOSE\n"); 
					}
#line 2207 "TCML.cpp"
    break;

  case 96: /* end_component_sign: BRACKET_OPEN SLASH component_type  */
#line 529 "TCML.y"
                                        {
						TCML_TRACE("end_component_sign	->BRACKET_OPEN SLASH component_type\n");
						if(0!=close_current_component(tcml_type))
						{
							TCML_TRACE("compile error 001\n");
							return -1;							
						}
					}
#line 2220 "TCML.cpp"
    break;

  case 97: /* end_component: end_component_sign BRACKET_CLOSE  */
#line 539 "TCML.y"
                                        {
						TCML_TRACE("end_component		->end_component_sign BRACKET_CLOSE\n");
					}
#line 2228 "TCML.cpp"
    break;

  case 98: /* component_def: start_component component_def_list end_component  */
#line 544 "TCML.y"
                                        {
						TCML_TRACE("component_def		->start_component component_def_list end_component\n");
					}
#line 2236 "TCML.cpp"
    break;

  case 99: /* component_def: start_component end_component  */
#line 548 "TCML.y"
                                        {
						TCML_TRACE("component_def		->start_component end_component\n");
					}
#line 2244 "TCML.cpp"
    break;

  case 100: /* component_def_list: component_def  */
#line 553 "TCML.y"
                                        {
						TCML_TRACE("component_def_list	->component_def\n");
					}
#line 2252 "TCML.cpp"
    break;

  case 101: /* component_def_list: component_def_list component_def  */
#line 557 "TCML.y"
                                        {
						TCML_TRACE("component_def_list	->component_def_list component_def\n");
					}
#line 2260 "TCML.cpp"
    break;

  case 102: /* start_frame_sign: BRACKET_OPEN FRAME  */
#line 562 "TCML.y"
                                        {
						TCML_TRACE("start_frame_sign		->BRACKET_OPEN FRAME\n");
						if(0!=add_frame())
						{
							TCML_TRACE("compile error 004\n");
							return -1;
						}
					}
#line 2273 "TCML.cpp"
    break;

  case 103: /* start_frame: start_frame_sign set_attr_list BRACKET_CLOSE  */
#line 572 "TCML.y"
                                        {
						TCML_TRACE("start_frame_sign	->BRACKET_OPEN FRAME set_attr_list BRACKET_CLOSE\n");	
					}
#line 2281 "TCML.cpp"
    break;

  case 104: /* start_frame: start_frame_sign BRACKET_CLOSE  */
#line 576 "TCML.y"
                                        {
						TCML_TRACE("start_frame_sign	->BRACKET_OPEN FRAME BRACKET_CLOSE\n");
					}
#line 2289 "TCML.cpp"
    break;

  case 105: /* end_frame: BRACKET_OPEN SLASH FRAME BRACKET_CLOSE  */
#line 581 "TCML.y"
                                        {
						TCML_TRACE("end_frame		->BRACKET_OPEN SLASH FRAME BRACKET_CLOSE\n");

					}
#line 2298 "TCML.cpp"
    break;

  case 106: /* frame_def: start_frame component_def_list end_frame  */
#line 587 "TCML.y"
                                        {
						TCML_TRACE("frame_def		->start_frame component_def_list end_frame\n");
					}
#line 2306 "TCML.cpp"
    break;

  case 107: /* frame_def: start_frame end_frame  */
#line 591 "TCML.y"
                                        {
						TCML_TRACE("frame_def		->start_frame end_frame\n");
					}
#line 2314 "TCML.cpp"
    break;

  case 108: /* start_tcml: BRACKET_OPEN TCML BRACKET_CLOSE  */
#line 596 "TCML.y"
                                        {
						TCML_TRACE("start_tcml		->BRACKET_OPEN TCML BRACKET_CLOSE\n");
					}
#line 2322 "TCML.cpp"
    break;

  case 109: /* end_tcml: BRACKET_OPEN SLASH TCML BRACKET_CLOSE  */
#line 601 "TCML.y"
                                        {
						TCML_TRACE("end_tcml		->BRACKET_OPEN SLASH TCML BRACKET_CLOSE\n");
					}
#line 2330 "TCML.cpp"
    break;

  case 110: /* frame_def_list: frame_def  */
#line 606 "TCML.y"
                                        {
						TCML_TRACE("frame_def_list		->frame_def\n");
					}
#line 2338 "TCML.cpp"
    break;

  case 111: /* frame_def_list: frame_def_list frame_def  */
#line 610 "TCML.y"
                                        {
						TCML_TRACE("frame_def_list		->frame_def_list frame_def\n");
					}
#line 2346 "TCML.cpp"
    break;

  case 112: /* root: start_tcml header frame_def_list end_tcml  */
#line 615 "TCML.y"
                                        {
						TCML_TRACE("root			->start_tcml header frame_def_list end_tcml\n");
						return 0;
					}
#line 2355 "TCML.cpp"
    break;


#line 2359 "TCML.cpp"

      default: break;
    }
  /* User semantic actions sometimes alter yychar, and that requires
     that yytoken be updated with the new translation.  We take the
     approach of translating immediately before every use of yytoken.
     One alternative is translating here after every semantic action,
     but that translation would be missed if the semantic action invokes
     YYABORT, YYACCEPT, or YYERROR immediately after altering yychar or
     if it invokes YYBACKUP.  In the case of YYABORT or YYACCEPT, an
     incorrect destructor might then be invoked immediately.  In the
     case of YYERROR or YYBACKUP, subsequent parser actions might lead
     to an incorrect destructor call or verbose syntax error message
     before the lookahead is translated.  */
  YY_SYMBOL_PRINT ("-> $$ =", YY_CAST (yysymbol_kind_t, yyr1[yyn]), &yyval, &yyloc);

  YYPOPSTACK (yylen);
  yylen = 0;

  *++yyvsp = yyval;

  /* Now 'shift' the result of the reduction.  Determine what state
     that goes to, based on the state we popped back to and the rule
     number reduced by.  */
  {
    const int yylhs = yyr1[yyn] - YYNTOKENS;
    const int yyi = yypgoto[yylhs] + *yyssp;
    yystate = (0 <= yyi && yyi <= YYLAST && yycheck[yyi] == *yyssp
               ? yytable[yyi]
               : yydefgoto[yylhs]);
  }

  goto yynewstate;


/*--------------------------------------.
| yyerrlab -- here on detecting error.  |
`--------------------------------------*/
yyerrlab:
  /* Make sure we have latest lookahead translation.  See comments at
     user semantic actions for why this is necessary.  */
  yytoken = yychar == TCMLEMPTY ? YYSYMBOL_YYEMPTY : YYTRANSLATE (yychar);
  /* If not already recovering from an error, report this error.  */
  if (!yyerrstatus)
    {
      ++yynerrs;
      yyerror (YY_("syntax error"));
    }

  if (yyerrstatus == 3)
    {
      /* If just tried and failed to reuse lookahead token after an
         error, discard it.  */

      if (yychar <= TCMLEOF)
        {
          /* Return failure if at end of input.  */
          if (yychar == TCMLEOF)
            YYABORT;
        }
      else
        {
          yydestruct ("Error: discarding",
                      yytoken, &yylval);
          yychar = TCMLEMPTY;
        }
    }

  /* Else will try to reuse lookahead token after shifting the error
     token.  */
  goto yyerrlab1;


/*---------------------------------------------------.
| yyerrorlab -- error raised explicitly by YYERROR.  |
`---------------------------------------------------*/
yyerrorlab:
  /* Pacify compilers when the user code never invokes YYERROR and the
     label yyerrorlab therefore never appears in user code.  */
  if (0)
    YYERROR;
  ++yynerrs;

  /* Do not reclaim the symbols of the rule whose action triggered
     this YYERROR.  */
  YYPOPSTACK (yylen);
  yylen = 0;
  YY_STACK_PRINT (yyss, yyssp);
  yystate = *yyssp;
  goto yyerrlab1;


/*-------------------------------------------------------------.
| yyerrlab1 -- common code for both syntax error and YYERROR.  |
`-------------------------------------------------------------*/
yyerrlab1:
  yyerrstatus = 3;      /* Each real token shifted decrements this.  */

  /* Pop stack until we find a state that shifts the error token.  */
  for (;;)
    {
      yyn = yypact[yystate];
      if (!yypact_value_is_default (yyn))
        {
          yyn += YYSYMBOL_YYerror;
          if (0 <= yyn && yyn <= YYLAST && yycheck[yyn] == YYSYMBOL_YYerror)
            {
              yyn = yytable[yyn];
              if (0 < yyn)
                break;
            }
        }

      /* Pop the current state because it cannot handle the error token.  */
      if (yyssp == yyss)
        YYABORT;


      yydestruct ("Error: popping",
                  YY_ACCESSING_SYMBOL (yystate), yyvsp);
      YYPOPSTACK (1);
      yystate = *yyssp;
      YY_STACK_PRINT (yyss, yyssp);
    }

  YY_IGNORE_MAYBE_UNINITIALIZED_BEGIN
  *++yyvsp = yylval;
  YY_IGNORE_MAYBE_UNINITIALIZED_END


  /* Shift the error token.  */
  YY_SYMBOL_PRINT ("Shifting", YY_ACCESSING_SYMBOL (yyn), yyvsp, yylsp);

  yystate = yyn;
  goto yynewstate;


/*-------------------------------------.
| yyacceptlab -- YYACCEPT comes here.  |
`-------------------------------------*/
yyacceptlab:
  yyresult = 0;
  goto yyreturnlab;


/*-----------------------------------.
| yyabortlab -- YYABORT comes here.  |
`-----------------------------------*/
yyabortlab:
  yyresult = 1;
  goto yyreturnlab;


/*-----------------------------------------------------------.
| yyexhaustedlab -- YYNOMEM (memory exhaustion) comes here.  |
`-----------------------------------------------------------*/
yyexhaustedlab:
  yyerror (YY_("memory exhausted"));
  yyresult = 2;
  goto yyreturnlab;


/*----------------------------------------------------------.
| yyreturnlab -- parsing is finished, clean up and return.  |
`----------------------------------------------------------*/
yyreturnlab:
  if (yychar != TCMLEMPTY)
    {
      /* Make sure we have latest lookahead translation.  See comments at
         user semantic actions for why this is necessary.  */
      yytoken = YYTRANSLATE (yychar);
      yydestruct ("Cleanup: discarding lookahead",
                  yytoken, &yylval);
    }
  /* Do not reclaim the symbols of the rule whose action triggered
     this YYABORT or YYACCEPT.  */
  YYPOPSTACK (yylen);
  YY_STACK_PRINT (yyss, yyssp);
  while (yyssp != yyss)
    {
      yydestruct ("Cleanup: popping",
                  YY_ACCESSING_SYMBOL (+*yyssp), yyvsp);
      YYPOPSTACK (1);
    }
#ifndef yyoverflow
  if (yyss != yyssa)
    YYSTACK_FREE (yyss);
#endif

  return yyresult;
}

#line 620 "TCML.y"


/* programs */

/*
 * ???
 */
int
TCMLwrap()
{
  return 1;
}

/*
 * Report an error situation discovered in a production
 *
 * This does not do anything since we report all error situations through
 * idl_global->err() operations
 */
int
TCMLsyntaxerror(char *s)
{
    fprintf(stderr, "Syntax error: %s\n", s);
	return 0;
}
