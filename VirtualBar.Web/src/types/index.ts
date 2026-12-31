export type SpiritCategory = 'Whisky' | 'Rum' | 'Cognac' | 'Vodka' | 'Gin' | 'Tequila' | 'Brandy' | 'Other'
export type BottleCondition = 'Sealed' | 'Opened' | 'Empty'

export type FlavorTag =
  | 'Smoky' | 'Peaty' | 'Medicinal' | 'Maritime' | 'Vanilla' | 'Caramel' | 'Toffee'
  | 'Honey' | 'Chocolate' | 'Coffee' | 'Nutty' | 'Malty' | 'Creamy' | 'Fruity'
  | 'Citrus' | 'TropicalFruit' | 'DriedFruit' | 'Berry' | 'Floral' | 'Herbal'
  | 'Grassy' | 'Spicy' | 'Pepper' | 'Cinnamon' | 'Oak' | 'Sherry' | 'Leather' | 'Tobacco'

export interface Distillery {
  id: string
  name: string
  country: string | null
  region: string | null
  categories: string[]
}

/**
 * The `/distillery/:id` page (#129): the distillery plus aggregates over every non-deleted bottle of it, linked to a
 * catalog product or typed by hand. Its products come from the catalog browse with `distilleryId`.
 */
export interface DistilleryDetail {
  id: string
  name: string
  country: string | null
  region: string | null
  /** In enum order. */
  categories: SpiritCategory[]
  /** Its catalog products. */
  productsCount: number
  averageScore: number | null
  reviewsCount: number
  topFlavors: FlavorTag[]
  /** All distinct owners; `owners` holds at most the top 20. */
  ownersCount: number
  owners: ProductOwner[]
  /** How many of its bottles are for sale now; the listings themselves are on the products' pages. */
  listingsCount: number
  /** The admin-written description in the asked language, else Bulgarian, else null (#142). */
  about: string | null
  foundedYear: number | null
  /** An absolute `https://` address. */
  websiteUrl: string | null
  /** The live photos, the primary (the header) first, then in gallery order. */
  photos: DistilleryPhoto[]
}

/** A photo of a distillery (#142); the primary one is the page's header. */
/** A photo the shared `PhotoLightbox` shows at full size, with its alternative text (#237). */
export interface LightboxPhoto {
  url: string
  alt: string
}

export interface DistilleryPhoto {
  id: string
  url: string
  isPrimary: boolean
  sortOrder: number
}

/** A distillery's description in one language, as the admin's form reads and sends it (#142). */
export interface DistilleryTranslation {
  languageCode: 'bg' | 'en'
  about: string
}

/** The admin-written profile with every translation (#142); the PUT sends the same shape and replaces it whole. */
export interface DistilleryProfile {
  foundedYear: number | null
  websiteUrl: string | null
  translations: DistilleryTranslation[]
}

/** A distillery a page links to by name, such as one a news post is about (#142). */
export interface DistilleryLink {
  id: string
  name: string
}

export interface User {
  id: string
  email: string
  displayName: string
  bio?: string
  avatarUrl?: string
  country?: string
  city?: string
  createdAt: string
  isAdmin: boolean
}

export interface Bottle {
  id: string
  userId: string
  userDisplayName: string
  name: string
  distilleryId: string | null
  distilleryName: string | null
  productId?: string | null
  region?: string
  country?: string
  category: SpiritCategory
  age?: number
  vintageYear?: number
  abvPercent?: number
  volumeMl?: number
  /** The EAN/UPC on the bottle (#49), 8 to 14 digits. */
  barcode?: string | null
  condition: BottleCondition
  quantity: number
  description?: string
  isLimited: boolean
  isForSale: boolean
  forSaleQuantity: number
  /** How many of the owned bottles are reserved for buyers until they confirm receipt (#130). */
  reservedQuantity: number
  askingPrice?: number
  currency?: string
  images: BottleImage[]
  /**
   * The seller of the completed deal (#130) or the won auction (#215) this bottle came from; null for one added by hand,
   * and for a visitor (#261).
   */
  acquiredFromUserId?: string | null
  acquiredFromDisplayName?: string | null
  /** The running auction whose lot holds bottles of this entry (#215), shown to everyone; null when none does. */
  auctionId?: string | null
  /** The owner's shown deal ratings in short (#128), on the marketplace only; null for an owner with none. */
  ownerRating?: RatingSummary | null
  /** The brand of the bottle's catalog product (#205), or its distillery's name; null for an unlinked bottle. */
  productBrand?: string | null
  likesCount: number
  commentsCount: number
  averageScore?: number | null
  reviewsCount: number
  likedByMe: boolean
  createdAt: string
}

export interface BottleImage {
  id: string
  url: string
  isPrimary: boolean
  sortOrder: number
}

export interface BottleComment {
  id: string
  bottleId: string
  userId: string
  userDisplayName: string
  userAvatarUrl?: string
  content: string
  createdAt: string
}

export interface BottleReview {
  id: string
  bottleId: string
  userId: string
  userDisplayName: string
  userAvatarUrl: string | null
  score: number
  nose: string | null
  palate: string | null
  finish: string | null
  summary: string | null
  flavors: FlavorTag[]
  createdAt: string
  updatedAt: string
}

export interface BottleReviewsSummary {
  averageScore: number | null
  reviewsCount: number
  topFlavors: FlavorTag[]
  reviews: BottleReview[]
  myReview: BottleReview | null
}

export interface ReviewPayload {
  score: number
  nose?: string | null
  palate?: string | null
  finish?: string | null
  summary?: string | null
  flavors?: FlavorTag[] | null
}

export interface Message {
  id: string
  senderId: string
  senderDisplayName: string
  receiverId: string
  content: string
  isRead: boolean
  createdAt: string
}

/** A successful POST /auth/login, or POST /auth/register when no email confirmation is needed. */
export interface AuthResponse {
  token: string
  user: User
}

/**
 * POST /auth/register. With email confirmation on, the new account cannot sign in until the link in the email is
 * opened: the token is empty, the user is null and requiresEmailConfirmation is true. An email that already has an
 * account gets exactly the same answer, so the API never reveals which addresses are registered.
 */
export type RegisterResponse =
  | (AuthResponse & { requiresEmailConfirmation: false })
  | { token: string; user: null; requiresEmailConfirmation: true }

/** What AuthContext.register did: signed the user in, or left them to confirm their email first. */
export type RegisterOutcome = 'signedIn' | 'emailConfirmationRequired'

/** Body of an API error response. `reason` is present only where the API defines one, such as the auth endpoints. */
export interface ApiErrorBody {
  error?: string
  reason?: string
}

/** The languages the API writes its emails in (backend: EmailService.NormalizeLanguage). */
export type EmailLanguage = 'bg' | 'en'

/** The reasons the auth endpoints send (backend: AuthErrorReasons). Each one has a translation under `authErrors`. */
export type AuthErrorReason = 'InvalidCredentials' | 'LockedOut' | 'EmailNotConfirmed' | 'EmailTaken'

export interface UserProfile {
  id: string
  displayName: string
  bio?: string
  avatarUrl?: string
  country?: string
  city?: string
  bottleCount: number
  followerCount: number
  followingCount: number
  isFollowedByMe: boolean
}

export interface UserSearchResult {
  id: string
  displayName: string
  avatarUrl?: string
  bio?: string
  country?: string
  bottleCount: number
  followerCount: number
}

export interface NewsPostTranslation {
  languageCode: string
  title: string
  content: string
}

export interface NewsPost {
  id: string
  title: string
  content: string
  coverImageUrl?: string
  authorId: string
  authorDisplayName: string
  createdAt: string
  updatedAt: string
  translations: NewsPostTranslation[]
  /** The live distilleries the post is about, by name (#142). */
  distilleries?: DistilleryLink[]
}

export type FeedItemType = 'News' | 'NewBottle' | 'ForSale' | 'Reviewed'

export interface FeedItem {
  type: FeedItemType
  timestamp: string
  postId?: string
  postTitle?: string
  postContent?: string
  postCoverImageUrl?: string
  postAuthorDisplayName?: string
  /** The live distilleries a news item is about (#142); null on the other item types. */
  postDistilleries?: DistilleryLink[] | null
  bottleId?: string
  bottleName?: string
  bottleCategory?: string
  bottlePrimaryImageUrl?: string
  /** The bottle's owner; on a `Reviewed` item the reviewer is the actor instead. */
  bottleUserId?: string
  bottleUserDisplayName?: string
  askingPrice?: number
  currency?: string
  /** The reviewer of a `Reviewed` item. */
  actorUserId?: string | null
  actorDisplayName?: string | null
  actorAvatarUrl?: string | null
  reviewId?: string | null
  reviewScore?: number | null
  /** The start of the review's summary, already shortened by the API. */
  reviewSummary?: string | null
  /** At most three of the review's flavors. */
  reviewFlavors?: FlavorTag[] | null
  /** The catalog product the bottle is linked to, when it is not deleted. */
  productId?: string | null
  productName?: string | null
  /** The product's brand, or its distillery when it has none. */
  productBrand?: string | null
}

/** What a collector is writing in one conversation of the chat widget (#257). */
export interface ChatDraft {
  text: string
  /** The last attempt to send it failed. */
  notSent: boolean
}

export interface ConversationSummary {
  otherUserId: string
  otherUserDisplayName: string
  otherUserAvatarUrl?: string
  lastMessageContent: string
  lastMessageAt: string
  lastMessageIsFromMe: boolean
  unreadCount: number
}

export interface UpdatedProfile {
  displayName: string
  bio?: string
  avatarUrl?: string
  country?: string
  city?: string
}

export interface AddBottlePayload {
  name: string
  distilleryId?: string | null
  productId?: string | null
  region?: string
  country?: string
  category: SpiritCategory
  age?: number
  vintageYear?: number
  abvPercent?: number
  volumeMl?: number
  /** 8 to 14 digits (#49); anything else is refused, so the form sends only a valid one (`toBarcode`). */
  barcode?: string | null
  condition: BottleCondition
  quantity: number
  description?: string
  isLimited: boolean
}

// Update takes the same shape as add: the API assigns every field blindly, so even a
// quantity-only edit has to echo the bottle back in full or it would blank the rest.
export type UpdateBottlePayload = AddBottlePayload

export interface MarketplaceFilters {
  search?: string
  category?: string
  sort?: 'price_asc' | 'price_desc' | 'newest'
}

/**
 * Mirrors ProductDto one-for-one. The API always serialises every field and uses null for "unknown",
 * so the properties are required-but-nullable rather than optional — optional would let a caller
 * assemble a half-built object and still satisfy the type.
 */
export interface Product {
  id: string
  name: string
  brand: string | null
  distilleryId: string | null
  distilleryName: string | null
  category: SpiritCategory
  country: string | null
  region: string | null
  age: number | null
  /** The year of distillation of a vintage-dated product (#59); sent by the search and the product page. */
  vintageYear?: number | null
  /** The year of a yearly edition (#59); never set together with `vintageYear`. */
  releaseYear?: number | null
  abvPercent: number | null
  volumeMl: number | null
  barcode: string | null
  imageUrl: string | null
}

/** One page of a list; `hasMore` comes from the server fetching one row past the page. */
export interface PagedResult<T> {
  items: T[]
  hasMore: boolean
}

/**
 * The order of `/catalog` (the API's `ProductSort`, sent by name). `Name` is the default without a search term and
 * `Relevance` (name starts with the term first) with one; `TopRated` ranks products with 3+ reviews first (#56).
 */
export type ProductSort = 'Name' | 'Relevance' | 'TopRated' | 'MostReviewed' | 'Popular' | 'ForSale'

/** A product on a `/catalog` card, with its community counts over every linked bottle. */
export interface ProductCard extends Product {
  ownersCount: number
  averageScore: number | null
  reviewsCount: number
  listingsCount: number
}

export interface ProductOwner {
  userId: string
  displayName: string
  avatarUrl: string | null
  /** Physical bottles: the sum of `quantity` over the owner's linked bottles. */
  bottleCount: number
}

/** A linked bottle that is listed for sale; `askingPrice` is per bottle. */
export interface ProductListing {
  bottleId: string
  sellerId: string
  sellerDisplayName: string
  sellerAvatarUrl: string | null
  forSaleQuantity: number
  askingPrice: number | null
  currency: string | null
  condition: BottleCondition
  vintageYear: number | null
  forSaleAt: string | null
  /** The seller's shown deal ratings in short (#128); null for a seller with none. */
  sellerRating: RatingSummary | null
}

/** The `/product/:id` page: the product plus aggregates over every non-deleted linked bottle. */
/** Another vintage or edition of a product's line (#59), with the same kind of year as the product listing it. */
export interface ProductYear {
  id: string
  name: string
  year: number
  averageScore: number | null
  listingsCount: number
}

export type ProductOrigin = 'Seeded' | 'Approved'

/**
 * A catalog product's own fields as stored, for the admin's edit form (#126). `brand` does not fall back to the
 * distillery, so saving the form never writes a brand nobody gave.
 */
export interface ProductEdit {
  id: string
  name: string
  brand: string | null
  distilleryId: string | null
  distilleryName: string | null
  category: SpiritCategory
  country: string | null
  region: string | null
  age: number | null
  vintageYear: number | null
  releaseYear: number | null
  abvPercent: number | null
  volumeMl: number | null
  barcode: string | null
  imageUrl: string | null
  description: string | null
  origin: ProductOrigin
  editedAt: string | null
}

/** Every editable field of a product (#126): the edit replaces them all, an empty one is cleared. The image has endpoints of its own. */
export type UpdateProductPayload = Omit<ProductEdit, 'id' | 'distilleryName' | 'imageUrl' | 'origin' | 'editedAt'>

/** What a merge moves from the duplicate to the product that stays (#126): would move on a dry run, moved otherwise. */
export interface ProductMergeResult {
  productId: string
  targetProductId: string
  dryRun: boolean
  bottlesMoved: number
  barcodesMoved: number
  wishesMoved: number
  /** Wishes removed because their collector already wishes for the product that stays. */
  wishesRemoved: number
  requestsMoved: number
}

export interface ProductDetail extends Product {
  /** The year of distillation of a vintage-dated product; never set together with `releaseYear` (#59). */
  vintageYear: number | null
  /** The year of a yearly edition; it links the series but is not the bottle's vintage. */
  releaseYear: number | null
  /** The other vintages, or the other editions, of the product's line, oldest first; empty when undated. */
  otherYears: ProductYear[]
  description: string | null
  averageScore: number | null
  reviewsCount: number
  topFlavors: FlavorTag[]
  /** All distinct owners; `owners` holds at most the top 20. */
  ownersCount: number
  owners: ProductOwner[]
  /** How many current listings there are; sent to everyone, like the catalog card's `listingsCount`. */
  listingsCount: number
  /** The current listings, newest first; always empty for a visitor (#102). */
  listings: ProductListing[]
  /** The newest 5; the rest come from the paged product reviews endpoint. */
  latestReviews: BottleReview[]
  /** The running auctions with a bottle of this product, the soonest to end first, at most 10 (#215). */
  auctions: AuctionCard[]
}

/** Where a barcode lookup found its answer (#49). */
export type BarcodeSource = 'Catalog' | 'Collectors' | 'Bottles'

/** What other collectors' bottles say about a barcode no catalog product has (#49): each field is what most of them carry. */
export interface BarcodeSuggestion {
  name: string
  category: SpiritCategory
  distilleryId: string | null
  distilleryName: string | null
  age: number | null
  vintageYear: number | null
  abvPercent: number | null
  volumeMl: number | null
  country: string | null
  region: string | null
}

/**
 * The answer to a barcode (#49): a catalog product (`Catalog`, `Collectors`), or a suggestion from collectors' bottles
 * not yet in the catalog (`Bottles`). `collectors` is how many collectors back it (0 for the catalog's own barcode).
 */
export interface BarcodeLookup {
  source: BarcodeSource
  product: Product | null
  suggestion: BarcodeSuggestion | null
  collectors: number
}

/** A barcode collectors gave a catalog product, as the admin list shows it (#49). */
export interface ProductBarcode {
  id: string
  barcode: string
  productId: string
  productName: string
  productBrand: string | null
  addedByUserId: string
  addedByDisplayName: string
  collectors: number
  /** The barcode, in any form, also belongs to another live product. */
  conflict: boolean
  createdAt: string
}

export type ProductRequestStatus = 'Pending' | 'Approved' | 'Rejected'

export interface ProductRequest {
  id: string
  name: string
  brand?: string | null
  distilleryId?: string | null
  distilleryName?: string | null
  category: SpiritCategory
  age?: number | null
  /** The requested year of distillation (#59). */
  vintageYear?: number | null
  /** The requested year of a yearly edition (#59). */
  releaseYear?: number | null
  abvPercent?: number | null
  volumeMl?: number | null
  barcode?: string | null
  country?: string | null
  region?: string | null
  userNote?: string | null
  status: ProductRequestStatus
  adminNote?: string | null
  requesterId: string
  requesterDisplayName: string
  resolvedProductId?: string | null
  sourceBottleId?: string | null
  createdAt: string
  respondedAt?: string | null
}

export interface CreateProductRequestPayload {
  name: string
  brand?: string | null
  distilleryId?: string | null
  category: SpiritCategory
  age?: number | null
  abvPercent?: number | null
  volumeMl?: number | null
  barcode?: string | null
  country?: string | null
  region?: string | null
  userNote?: string | null
  sourceBottleId?: string | null
}

export interface ApproveProductRequestPayload {
  existingProductId?: string | null
  name?: string | null
  brand?: string | null
  distilleryId?: string | null
  category?: SpiritCategory | null
  age?: number | null
  abvPercent?: number | null
  volumeMl?: number | null
  barcode?: string | null
  country?: string | null
  region?: string | null
  description?: string | null
  adminNote?: string | null
  useSourceBottleImage: boolean
}

export interface RejectProductRequestPayload {
  adminNote?: string | null
}

export interface CreateNewsPostPayload {
  coverImageUrl?: string
  translations: NewsPostTranslation[]
  /** The distilleries the post is about (#142); an update replaces them, so the form always sends them. */
  distilleryIds: string[]
}

export interface WishListItem {
  id: string
  bottleName: string | null
  distilleryId: string | null
  distilleryName: string | null
  category: SpiritCategory | null
  /** A wish for this exact catalog product: only listings of bottles linked to it match. */
  productId: string | null
  /** Null when the product was removed from the catalog. */
  productName: string | null
  /** The product's brand, or its distillery when it has none (#159); null when `productName` is. */
  productBrand: string | null
  imageUrl: string | null
  createdAt: string
}

export interface PublicWishListItem {
  id: string
  bottleName: string | null
  distilleryId: string | null
  distilleryName: string | null
  category: SpiritCategory | null
  productId: string | null
  productName: string | null
  productBrand: string | null
  imageUrl: string | null
  userId: string
  userDisplayName: string
  createdAt: string
}

export type BadgeType =
  | 'FirstBottle' | 'Collector5' | 'Collector10' | 'Collector25' | 'Collector50' | 'Collector100'
  | 'Explorer3' | 'Explorer5' | 'LimitedHunter'
  | 'Liked10' | 'Liked50' | 'Liked100'
  | 'FirstFollower' | 'Popular10' | 'Influencer50'
  | 'FirstListing' | 'FirstSale' | 'FirstPurchase'
  | 'FirstCatalogProduct'
  | 'FirstReview' | 'Reviewer10' | 'Reviewer50'
  | 'FirstAuctionSold' | 'Auctioneer5'

export interface UserBadge {
  badge: BadgeType
  awardedAt: string
}

export interface BadgeProgress {
  badge: BadgeType
  threshold: number
  current: number
  earned: boolean
  awardedAt: string | null
}

export type NotificationType = 'BottleLiked' | 'BottleCommented' | 'NewFollower' | 'NewMessage' | 'NewBottleFromFollowing' | 'BottleListedForSale' | 'WishListMatch' | 'OfferReceived' | 'OfferAccepted' | 'OfferDeclined' | 'BottleReviewed' | 'BadgeEarned' | 'ProductRequestApproved' | 'ProductRequestRejected' | 'SaleCompleted' | 'DealCancelled' | 'DealRated' | 'AddToBarOffered'
  | AuctionNotificationType

/** The auction notifications (#215): each one's `resourceId` is the auction and `resourceName` its title. */
export type AuctionNotificationType =
  | 'AuctionStarted' | 'AuctionFirstBid' | 'AuctionOutbid' | 'AuctionEndingSoon' | 'AuctionWon' | 'AuctionLost'
  | 'AuctionEnded' | 'AuctionCancelled' | 'AuctionBuyerBackedOut' | 'AuctionLotOffered' | 'AuctionLotOfferAnswered'
  | 'AuctionWishListMatch' | 'AuctionSaleCompleted' | 'AuctionDealCancelled' | 'AuctionDealRated'
  | 'AuctionAddToBarOffered'

export interface NotificationItem {
  id: string
  type: NotificationType
  actorId: string
  actorDisplayName: string
  resourceId?: string
  resourceName?: string
  isRead: boolean
  createdAt: string
}

export interface NotificationSummary {
  notifications: NotificationItem[]
  unreadCount: number
}

export type PriceConfidence = 'Low' | 'Medium' | 'High'
export type PriceSource = 'ClaudeResearch' | 'Internal'

export interface PriceCitation {
  url: string
  title: string
}

export interface PriceEstimate {
  estimatedPrice: number
  lowEstimate: number | null
  highEstimate: number | null
  currency: string
  sampleSize: number
  source: PriceSource
  confidence: PriceConfidence
  asOf: string
  sources: PriceCitation[]
}

export interface BottlePriceLine {
  bottleId: string
  name: string
  estimatedPrice: number | null
  quantity: number
  currency: string
  confidence: PriceConfidence
  source: PriceSource
  countedInTotal: boolean
}

export interface CollectionValue {
  totalValue: number
  currency: string
  pricedCount: number
  totalCount: number
  items: BottlePriceLine[]
}

/**
 * `AwaitingReceipt`: the seller accepted and a bottle is reserved until the buyer confirms receiving it (#130).
 * `Accepted`: a completed deal. `Cancelled`: a deal one side ended before the buyer confirmed.
 */
export type OfferStatus = 'Pending' | 'AwaitingReceipt' | 'Accepted' | 'Declined' | 'Withdrawn' | 'Cancelled'

/** What the buyer of a completed deal chose to do with the bottle (#218); meaningful only for an `Accepted` offer. */
export type OfferBarChoice = 'Added' | 'Pending' | 'Skipped'

export interface Offer {
  id: string
  bottleId: string
  bottleName: string
  /** The brand of the bottle's catalog product, or its distillery's name (#287); null for an unlinked bottle. */
  productBrand: string | null
  buyerId: string
  buyerDisplayName: string
  sellerId: string
  sellerDisplayName: string
  offeredPrice: number
  currency: string
  message: string | null
  status: OfferStatus
  respondedAt: string | null
  completedAt: string | null
  cancelledAt: string | null
  createdAt: string
  /** Whether the buyer added the bottle of a completed deal to their bar (#218). */
  barChoice: OfferBarChoice
  /** When the rating window of a deal that ended closes (#128), after receipt or cancellation; null otherwise. */
  ratingClosesAt: string | null
  /** The current collector's own rating of the deal; null when they have not rated it. */
  myRating: DealRating | null
}

/** A collector's side in a deal (#128). */
export type DealRole = 'Seller' | 'Buyer'

/** What a rated deal was: an accepted offer (#128) or an auction's sale (#215). */
export type DealKind = 'Offer' | 'Auction'

/**
 * One side's rating of the other after a deal (#128). `isShown`: the other side has rated too, or the rating window has
 * closed; until then only its rater sees it, and only until then can they change it.
 */
export interface DealRating {
  id: string
  kind: DealKind
  /** The offer of an `Offer` deal; null for an auction's. */
  offerId: string | null
  /** The auction deal and its auction of an `Auction` deal (#215); null for an offer's. */
  auctionDealId: string | null
  auctionId: string | null
  /** The bottle of an offer, or the auction's title. */
  dealTitle: string
  raterId: string
  raterDisplayName: string
  raterAvatarUrl: string | null
  ratedUserId: string
  ratedAs: DealRole
  stars: number
  comment: string | null
  dealCompleted: boolean
  isShown: boolean
  createdAt: string
}

/**
 * A deal its side can rate: an offer (#128) or an auction deal (#215), with the rating window, the caller's rating so
 * far and the endpoints that save one.
 */
export interface RateableDeal {
  ratingClosesAt: string | null
  myRating: DealRating | null
  rate: (payload: RateDealPayload) => Promise<unknown>
  update: (payload: RateDealPayload) => Promise<unknown>
}

/** A collector's shown deal ratings in short (#128). */
export interface RatingSummary {
  average: number
  count: number
}

/** A collector's shown deal ratings (#128): the summary over all of them and one page, newest first. */
export interface UserRatings {
  average: number | null
  count: number
  asSellerCount: number
  asBuyerCount: number
  items: DealRating[]
  hasMore: boolean
}

/** Stars 1 to 5 and an optional comment, given or changed (#128). */
export interface RateDealPayload {
  stars: number
  comment?: string
}

export interface AuthContextValue {
  user: User | null
  token: string | null
  isAuthenticated: boolean
  login: (email: string, password: string) => Promise<void>
  register: (email: string, password: string, displayName: string, language: EmailLanguage) => Promise<RegisterOutcome>
  logout: () => void
  updateUser: (patch: Partial<User>) => void
}

export interface ChatContextValue {
  inboxOpen: boolean
  openInbox: () => void
  closeInbox: () => void
  toggleInbox: () => void
  activeUserId: string | null
  openChat: (userId: string) => void
  closeChat: () => void
}

/** `Sold`: ended with a winner; what happens to the lot after that is its deals' story (#215). */
export type AuctionStatus = 'Active' | 'Cancelled' | 'Unsold' | 'Sold'

/**
 * A lot's sale to its winner, or its offer to a next bidder (#215). `Offered`: the seller offered it to the next bidder,
 * who answers by `answerDueAt`. `AwaitingReceipt` → `Completed` or `Cancelled`, as an accepted offer.
 */
export type AuctionDealStatus = 'Offered' | 'AwaitingReceipt' | 'Completed' | 'Cancelled' | 'Declined' | 'Expired'

/** The `reason` of an auction refusal (`AuctionErrorReasons`), API contract. */
export type AuctionErrorReason = 'NoBottleLeft' | 'BidTooLow' | 'AuctionEnded' | 'TooManyRunning' | 'HasBids' | 'PhotoRequired'

/** An auction on a card: the list, the product page, and the caller's Selling and Bidding lists. */
export interface AuctionCard {
  id: string
  title: string
  coverImageUrl: string | null
  /** How many bottles the lot holds, counting each entry's quantity. */
  bottlesCount: number
  currency: string
  /** The highest bid, or the starting price before the first bid. */
  currentPrice: number
  bidsCount: number
  endsAt: string
  status: AuctionStatus
  /** In the Selling and Bidding lists only: the deal the caller sees on the auction's page; null elsewhere. */
  deal: AuctionDeal | null
}

export interface AuctionDeal {
  id: string
  auctionId: string
  buyerId: string
  buyerDisplayName: string
  price: number
  currency: string
  status: AuctionDealStatus
  /** Whether the buyer of a completed deal added the lot to their bar (#218's choice). */
  barChoice: OfferBarChoice
  offeredAt: string | null
  answerDueAt: string | null
  acceptedAt: string | null
  completedAt: string | null
  cancelledAt: string | null
  cancelledByBuyer: boolean
  sellerDecisionDueAt: string | null
  /** When the rating window of a deal that ended closes; null otherwise. */
  ratingClosesAt: string | null
  /** The caller's own rating of the deal; null when they have not rated it. */
  myRating: DealRating | null
}

export interface AuctionItem {
  bottleId: string
  name: string
  distilleryId: string | null
  distilleryName: string | null
  productId: string | null
  /** The brand of the bottle's catalog product, or its distillery's name; null for an unlinked bottle (#298). */
  productBrand: string | null
  category: SpiritCategory
  age: number | null
  vintageYear: number | null
  volumeMl: number | null
  condition: BottleCondition
  /** The bottle's cover: its primary photo, else its first one. */
  coverImageUrl: string | null
  /** Every photo of the bottle, the cover first (#237). */
  imageUrls: string[]
  quantity: number
}

export interface AuctionBid {
  amount: number
  placedAt: string
  /** "Наддаващ N": the order of the bidder's first bid. */
  bidderNumber: number
  /** The bidder's name, for the seller only. */
  bidderDisplayName: string | null
  isMine: boolean
}

export interface AuctionSeller {
  id: string
  displayName: string
  avatarUrl: string | null
  /** The seller's shown deal ratings in short, for a logged-in caller; null otherwise or with none. */
  rating: RatingSummary | null
}

/** For the seller only: what they decide after a buyer backed out or a next bidder said no. */
export interface AuctionSellerDecision {
  dueAt: string
  /** The highest bidder who has had no deal yet; null when no bidder is left. */
  nextBidderId: string | null
  nextBidderNumber: number | null
  nextBidderDisplayName: string | null
  nextPrice: number | null
}

/** An auction's page, as the caller may see it (#215). */
export interface AuctionDetail {
  id: string
  title: string
  description: string | null
  coverImageUrl: string | null
  bottlesCount: number
  seller: AuctionSeller
  items: AuctionItem[]
  currency: string
  startingPrice: number
  /** The highest bid, or the starting price before the first bid. */
  currentPrice: number
  /** The increment of the next bid: the seller's own, or the automatic one of the current price. */
  minIncrement: number
  incrementIsAutomatic: boolean
  /** The lowest bid accepted now: the starting price before the first bid. */
  nextMinimumBid: number
  /** Whether the highest bid reached the hidden reserve; null without a reserve. */
  reserveMet: boolean | null
  /** The hidden reserve, for the seller only. */
  reservePrice: number | null
  bidsCount: number
  /** Every bid, the highest first. */
  bids: AuctionBid[]
  startsAt: string
  endsAt: string
  status: AuctionStatus
  endedAt: string | null
  cancelledAt: string | null
  cancelledByAdmin: boolean
  isLeading: boolean
  isWatching: boolean
  /** The caller is the seller and the auction runs without a bid, so it can still change. */
  canEdit: boolean
  /** The server's clock when the page was read: the countdown runs from it, not from the viewer's clock. */
  serverNow: string
  /** The caller's deal: their own for a buyer, the latest for the seller; null for anyone else. */
  deal: AuctionDeal | null
  /** Every deal, the latest first, for the seller only. */
  deals: AuctionDeal[]
  pendingSellerDecision: AuctionSellerDecision | null
}

export interface AuctionItemRequest {
  bottleId: string
  quantity: number
}

export interface StartAuctionPayload {
  title: string | null
  description: string | null
  currency: string
  startingPrice: number
  minIncrement: number | null
  reservePrice: number | null
  durationDays: number
  items: AuctionItemRequest[]
  acceptLegalNotice: boolean
}

export interface EditAuctionPayload {
  title: string | null
  description: string | null
  startingPrice: number
  minIncrement: number | null
  reservePrice: number | null
}

/** A bid refused because another came first or the auction ended: `{ error, reason, auction }` with the fresh page. */
export interface BidRefusal extends ApiErrorBody {
  auction?: AuctionDetail
}
